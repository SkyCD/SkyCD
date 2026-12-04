using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.SDK.Plugins;
using SkyCD.Plugin.Runtime.Installation;
using SkyCD.Plugin.Runtime.Marketplace.Models;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.Plugins;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// Browse view of the plugin catalog beside the installed plugins in the Options dialog. Installed and
/// catalog content are independent: a failed catalog load never hides installed plugins.
/// </summary>
public partial class OptionsDialogViewModel
{
    private readonly SemaphoreSlim marketplaceInstallGate = new(1, 1);
    private IPluginMarketplaceService? marketplaceService;
    private CancellationTokenSource? marketplaceLifetime;
    private IReadOnlyList<MarketplacePluginItem> allMarketplaceItems = [];
    private bool marketplaceLoaded;
    private bool marketplaceCatalogIsEmpty;
    private bool marketplaceNeedsRefresh;
    private bool marketplaceReloadPending;
    private CancellationToken marketplaceConnectionLost;

    public bool IsMarketplaceOffline { get; private set; }

    public async Task SetMarketplaceConnectionAsync(CancellationToken connectionLost)
    {
        if (marketplaceLifetime is null || marketplaceConnectionLost == connectionLost)
        {
            return;
        }

        var wasMonitoring = marketplaceConnectionLost.CanBeCanceled;
        marketplaceConnectionLost = connectionLost;
        if (!wasMonitoring && !connectionLost.IsCancellationRequested)
        {
            return;
        }

        IsMarketplaceOffline = connectionLost.IsCancellationRequested;
        marketplaceLoaded = false;
        marketplaceNeedsRefresh = true;
        OnPropertyChanged(nameof(IsMarketplaceOffline));
        OnPropertyChanged(nameof(ShowMarketplaceStatusMessage));
        OnPropertyChanged(nameof(ShowMarketplaceEmptyState));
        NotifyMarketplacePaneStateChanged();
        RefreshMarketplaceCommand.NotifyCanExecuteChanged();
        RequestMarketplaceInstallCommand.NotifyCanExecuteChanged();
        OpenSelectedMarketplaceProjectUrlCommand.NotifyCanExecuteChanged();
        UpdateAllPluginsCommand.NotifyCanExecuteChanged();

        if (!IsMarketplaceOffline && (ShowPluginsSettingsSection || ShowPluginListSection))
        {
            if (IsMarketplaceLoading)
            {
                marketplaceReloadPending = true;
            }
            else
            {
                await LoadMarketplaceAsync(forceRefresh: true);
            }
        }
    }

    public ObservableCollection<MarketplacePluginItem> FilteredMarketplacePlugins { get; } = [];

    [ObservableProperty] private bool isMarketplaceBrowseSelected;

    [ObservableProperty] private bool isMarketplaceLoading;

    [ObservableProperty] private string marketplaceStatusMessage = string.Empty;

    [ObservableProperty] private string marketplaceFilterText = string.Empty;

    [ObservableProperty] private MarketplacePluginItem? selectedMarketplacePlugin;

    public Func<MarketplacePluginItem, Task<bool>>? ConfirmMarketplaceInstallAsync { get; set; }
    public Func<CancellationToken, Task>? RefreshAfterMarketplaceInstallAsync { get; set; }

    [ObservableProperty]
    private int pluginInstallRetryCount = AppOptionsDocument.DefaultPluginInstallRetryCount;

    public bool HasSelectedMarketplacePlugin => SelectedMarketplacePlugin is not null;

    public MarketplacePluginItem? SelectedInstalledMarketplacePackage => SelectedPlugin is { } plugin
        ? allMarketplaceItems.FirstOrDefault(item =>
            item.IsInstalled && string.Equals(item.InstalledPluginId, plugin.Id, StringComparison.OrdinalIgnoreCase))
        : null;

    /// <summary>The marketplace Overview tab shows its secondary "no description" line for a selected package without a summary.</summary>
    public bool ShowMarketplacePluginSummaryEmptyState =>
        SelectedMarketplacePlugin is { HasSummary: false };

    public bool HasSelectedMarketplaceProjectUrl =>
        ExternalLinkLauncher.IsLaunchable(SelectedMarketplacePlugin?.ProjectUrl);

    public bool ShowPluginViewSwitcher => IsPluginsCategorySelected && IsCurrentCategoryVisibleInSearch;

    public bool ShowInstalledPluginPathSection => ShowPluginPathSection && !IsMarketplaceBrowseSelected;

    public bool ShowInstalledPluginListSection => ShowPluginListSection && !IsMarketplaceBrowseSelected;

    public bool ShowInstalledPluginInfoSection => ShowPluginInfoSection && !IsMarketplaceBrowseSelected;

    public bool ShowMarketplaceSection =>
        IsPluginsCategorySelected && IsCurrentCategoryVisibleInSearch && IsMarketplaceBrowseSelected;

    public bool ShowMarketplaceEmptyState =>
        ShowMarketplaceSection && !IsMarketplaceOffline && !IsMarketplaceLoading && FilteredMarketplacePlugins.Count == 0;

    public bool ShowMarketplaceStatusMessage => !IsMarketplaceOffline && !string.IsNullOrWhiteSpace(MarketplaceStatusMessage);

    /// <summary>Attaches the catalog, installer and install-state services used by the Browse view.</summary>
    public void SetPluginMarketplace(IPluginMarketplaceService service)
    {
        marketplaceService = service ?? throw new ArgumentNullException(nameof(service));
        marketplaceLifetime ??= new CancellationTokenSource();
    }

    [RelayCommand]
    private async Task ShowInstalledPluginsAsync()
    {
        IsMarketplaceBrowseSelected = false;
        if (!marketplaceLoaded && !IsMarketplaceLoading)
        {
            await LoadMarketplaceAsync(forceRefresh: false);
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenSelectedMarketplaceProjectUrl))]
    private void OpenSelectedMarketplaceProjectUrl()
    {
        ExternalLinkLauncher.TryOpen(SelectedMarketplacePlugin?.ProjectUrl);
    }

    private bool CanOpenSelectedMarketplaceProjectUrl() =>
        CanUseMarketplaceNetwork() && ExternalLinkLauncher.IsLaunchable(SelectedMarketplacePlugin?.ProjectUrl);

    [RelayCommand]
    private async Task ShowMarketplacePluginsAsync()
    {
        IsMarketplaceBrowseSelected = true;
        if (!marketplaceLoaded && !IsMarketplaceLoading)
        {
            await LoadMarketplaceAsync(forceRefresh: false);
        }
    }

    private bool CanUseMarketplaceNetwork() => !marketplaceConnectionLost.IsCancellationRequested;

    [RelayCommand(CanExecute = nameof(CanUseMarketplaceNetwork))]
    private async Task RefreshMarketplaceAsync()
    {
        if (marketplaceService is null)
        {
            return;
        }

        await LoadMarketplaceAsync(forceRefresh: true);
    }

    private bool CanRequestMarketplaceInstall(MarketplacePluginItem? item) =>
        item is not null && CanUseMarketplaceNetwork();

    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(CanRequestMarketplaceInstall))]
    private async Task RequestMarketplaceInstallAsync(MarketplacePluginItem? item)
    {
        if (!CanUseMarketplaceNetwork() || marketplaceService is not { } service || marketplaceLifetime is null ||
            ConfirmMarketplaceInstallAsync is not { } confirm || item is null || !item.CanInstallOrUpdate)
        {
            return;
        }

        if (!item.IsInstalled)
        {
            SelectedMarketplacePlugin = item;
        }
        var lifetimeToken = marketplaceLifetime.Token;
        var connectionLost = marketplaceConnectionLost;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken, connectionLost);
        var cancellationToken = cancellation.Token;
        if (!await confirm(item) || cancellationToken.IsCancellationRequested || !item.CanInstallOrUpdate)
        {
            return;
        }

        item.BeginInstall();
        try
        {
            item.StatusMessage = LocalizationService.Current.Get(TextKeys.PluginInstallQueued);
            var retryCount = Math.Max(0, PluginInstallRetryCount);
            await marketplaceInstallGate.WaitAsync(cancellationToken);
            try
            {
                var result = await InstallWithRetriesAsync(service, item, retryCount, cancellationToken);
                if (result.IsSuccess && result.Status == PluginInstallOperationStatus.Installed &&
                    RefreshAfterMarketplaceInstallAsync is { } refresh)
                {
                    try
                    {
                        await refresh(lifetimeToken);
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException ||
                                                      !lifetimeToken.IsCancellationRequested)
                    {
                        PluginFailure.Publish(GetType(), "refresh after install", exception);
                    }
                }

                item.ApplyResult(result);
            }
            finally
            {
                marketplaceInstallGate.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (connectionLost.IsCancellationRequested && !lifetimeToken.IsCancellationRequested)
            {
                item.ApplyFailure(LocalizationService.Current.Get(TextKeys.MarketplaceNetworkRequired));
            }
            else
            {
                item.StatusMessage = string.Empty;
                item.IsBusy = false;
            }
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(GetType(), "install", exception);
            item.ApplyFailure(LocalizationService.Current.Format(TextKeys.PluginInstallFailedDetail, exception.Message));
        }

        RefreshFilteredMarketplacePlugins(keepSelection: true);
        OnPropertyChanged(nameof(HasAvailableMarketplaceUpdates));
        UpdateAllPluginsCommand.NotifyCanExecuteChanged();
    }

    private async Task<PluginInstallResult> InstallWithRetriesAsync(IPluginMarketplaceService service,
        MarketplacePluginItem item, int retryCount, CancellationToken cancellationToken)
    {
        for (var retry = 0; ; retry++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            item.StatusMessage = retry == 0
                ? LocalizationService.Current.Get(TextKeys.PluginDownloading)
                : LocalizationService.Current.Format(TextKeys.PluginInstallRetrying, retry, retryCount);

            try
            {
                var result = await service.StageInstallAsync(item.Release!, cancellationToken);
                if (result.IsSuccess)
                {
                    return result;
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (retry == retryCount)
                {
                    return result;
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested && retry < retryCount)
            {
                PluginFailure.Publish(GetType(), "install", exception);
            }

            item.StatusMessage = LocalizationService.Current.Format(TextKeys.PluginInstallRetryWaiting,
                retry + 1, retryCount);
            var delay = TimeSpan.FromMilliseconds(250 * (1 << Math.Min(retry, 4)));
            await Task.Delay(delay, cancellationToken);
        }
    }

    /// <summary>Loads the catalog once, or force-refreshes it; a failure keeps the installed list untouched.</summary>
    public async Task LoadMarketplaceAsync(bool forceRefresh, CancellationToken cancellationToken = default)
    {
        if (marketplaceService is null || !CanUseMarketplaceNetwork() || IsMarketplaceLoading)
        {
            return;
        }

        forceRefresh |= marketplaceNeedsRefresh;
        marketplaceNeedsRefresh = false;
        IsMarketplaceLoading = true;
        MarketplaceStatusMessage = string.Empty;
        marketplaceCatalogIsEmpty = false;
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, marketplaceLifetime?.Token ?? default, marketplaceConnectionLost);
        var token = linkedCancellation.Token;
        try
        {
            var snapshot = await marketplaceService.LoadAsync(forceRefresh, token);
            token.ThrowIfCancellationRequested();
            ApplyCatalogSnapshot(snapshot);
            marketplaceLoaded = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(GetType(), "install", exception);
            MarketplaceStatusMessage = LocalizationService.Current.Get(TextKeys.PluginCatalogFailure);
        }
        finally
        {
            IsMarketplaceLoading = false;
            OnPropertyChanged(nameof(ShowMarketplaceEmptyState));
            OnPropertyChanged(nameof(ShowMarketplacePaneEmptyState));
        }

        if (marketplaceReloadPending)
        {
            marketplaceReloadPending = false;
            if (marketplaceLifetime is { IsCancellationRequested: false } &&
                (ShowPluginsSettingsSection || ShowPluginListSection))
            {
                await LoadMarketplaceAsync(forceRefresh: true);
            }
        }
    }

    /// <summary>Loads the published snapshot once so the settings page can show repository states.</summary>
    private void EnsureMarketplaceSnapshot()
    {
        if ((!ShowPluginsSettingsSection && !(marketplaceNeedsRefresh && ShowPluginListSection)) ||
            marketplaceLoaded || IsMarketplaceLoading || marketplaceService is null)
        {
            return;
        }

        _ = LoadMarketplaceAsync(forceRefresh: false);
    }

    private void ApplyCatalogSnapshot(PluginCatalogSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ApplyPluginRepositoryStates(snapshot);
        MarketplaceStatusMessage = DescribeCatalog(snapshot);
        OnPropertyChanged(nameof(ShowMarketplaceStatusMessage));

        var states = marketplaceService?.GetInstallStates() ?? new Dictionary<string, PluginInstallState>();
        var items = snapshot.Packages
            .GroupBy(static package => package.PackageId, StringComparer.OrdinalIgnoreCase)
            .Select(static group => group.OrderBy(package => package,
                Comparer<MarketplacePackage>.Create(MarketplacePackage.CompareBestFirst)).First())
            .OrderBy(package => package, Comparer<MarketplacePackage>.Create(MarketplacePackage.CompareBestFirst))
            .Select(package => allMarketplaceItems.FirstOrDefault(item => item.IsBusy &&
                string.Equals(item.PackageId, package.PackageId, StringComparison.OrdinalIgnoreCase))
                ?? new MarketplacePluginItem(package, FindInstallState(states, package.PackageId)))
            .ToArray();

        allMarketplaceItems = items;
        marketplaceCatalogIsEmpty = items.Length == 0 &&
            !snapshot.IsOffline && !snapshot.HasTotalFailure && !snapshot.HasPartialFailure;
        RefreshFilteredMarketplacePlugins(keepSelection: true);
        OnPropertyChanged(nameof(HasAvailableMarketplaceUpdates));
        UpdateAllPluginsCommand.NotifyCanExecuteChanged();
    }

    private static PluginInstallState? FindInstallState(
        IReadOnlyDictionary<string, PluginInstallState> states, string packageId)
    {
        if (states.TryGetValue(packageId, out var direct) &&
            string.Equals(direct.PackageId ?? direct.PluginId, packageId, StringComparison.OrdinalIgnoreCase))
        {
            return direct;
        }

        return states.Values.FirstOrDefault(state =>
            string.Equals(state.PackageId ?? state.PluginId, packageId, StringComparison.OrdinalIgnoreCase));
    }

    private static string DescribeCatalog(PluginCatalogSnapshot snapshot)
    {
        if (snapshot.IsOffline)
        {
            return LocalizationService.Current.Get(TextKeys.PluginCatalogOffline);
        }

        if (snapshot.HasTotalFailure)
        {
            return LocalizationService.Current.Get(TextKeys.PluginCatalogFailure);
        }

        if (snapshot.HasPartialFailure)
        {
            return LocalizationService.Current.Get(TextKeys.PluginCatalogPartialFailure);
        }

        return string.Empty;
    }

    private void RefreshFilteredMarketplacePlugins(bool keepSelection = false)
    {
        var wasBrowsingMarketplace = IsMarketplaceBrowseSelected;
        var previousPackageId = keepSelection ? SelectedMarketplacePlugin?.PackageId : null;
        var browseItems = allMarketplaceItems
            .Where(item => !item.IsInstalled)
            .ToArray();
        var filtered = browseItems
            .Where(item => item.MatchesFilter(MarketplaceFilterText))
            .ToArray();
        marketplaceHasBrowseItems = browseItems.Length > 0;

        FilteredMarketplacePlugins.Clear();
        foreach (var item in filtered)
        {
            FilteredMarketplacePlugins.Add(item);
        }

        SelectedMarketplacePlugin = filtered.FirstOrDefault(item =>
            string.Equals(item.PackageId, previousPackageId, StringComparison.OrdinalIgnoreCase))
            ?? filtered.FirstOrDefault();
        IsMarketplaceBrowseSelected = wasBrowsingMarketplace;
        OnPropertyChanged(nameof(SelectedInstalledMarketplacePackage));
        OnPropertyChanged(nameof(ShowMarketplaceEmptyState));
        OnPropertyChanged(nameof(MarketplacePluginsHeader));
        OnPropertyChanged(nameof(MarketplacePluginsCount));
        OnPropertyChanged(nameof(ShowMarketplacePaneEmptyState));
        OnPropertyChanged(nameof(ShowMarketplacePaneFilterEmptyState));
        OnPropertyChanged(nameof(ShowMarketplacePaneList));
    }

    partial void OnMarketplaceFilterTextChanged(string value) => RefreshFilteredMarketplacePlugins();

    partial void OnSelectedMarketplacePluginChanged(MarketplacePluginItem? value)
    {
        OnPropertyChanged(nameof(HasSelectedMarketplacePlugin));
        OnPropertyChanged(nameof(ShowMarketplacePluginSummaryEmptyState));
        OnPropertyChanged(nameof(HasSelectedMarketplaceProjectUrl));
        OpenSelectedMarketplaceProjectUrlCommand.NotifyCanExecuteChanged();
        if (value is not null) IsMarketplaceBrowseSelected = true;
    }

    partial void OnIsMarketplaceBrowseSelectedChanged(bool value) => NotifyMarketplaceVisibilityChanged();

    partial void OnIsMarketplaceLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(MarketplacePluginsHeader));
        NotifyMarketplacePaneStateChanged();
    }

    partial void OnMarketplaceStatusMessageChanged(string value) =>
        OnPropertyChanged(nameof(ShowMarketplaceStatusMessage));

    private void NotifyMarketplacePaneStateChanged()
    {
        OnPropertyChanged(nameof(ShowMarketplacePaneEmptyState));
        OnPropertyChanged(nameof(ShowMarketplacePaneFilterEmptyState));
        OnPropertyChanged(nameof(ShowMarketplacePaneList));
    }

    private void NotifyMarketplaceVisibilityChanged()
    {
        OnPropertyChanged(nameof(ShowPluginViewSwitcher));
        OnPropertyChanged(nameof(ShowInstalledPluginPathSection));
        OnPropertyChanged(nameof(ShowInstalledPluginListSection));
        OnPropertyChanged(nameof(ShowInstalledPluginInfoSection));
        OnPropertyChanged(nameof(ShowMarketplaceSection));
        OnPropertyChanged(nameof(ShowMarketplaceEmptyState));
        OnPropertyChanged(nameof(ShowMarketplacePaneFilterEmptyState));
        OnPropertyChanged(nameof(ShowMarketplacePaneList));
    }

    private void DisposeMarketplace()
    {
        try
        {
            marketplaceLifetime?.Cancel();
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(GetType(), "install", exception);
        }
        finally
        {
            marketplaceLifetime?.Dispose();
            marketplaceLifetime = null;
        }
    }
}

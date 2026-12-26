using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Core.Localization;
using SkyCD.Documents;
using SkyCD.SDK.Plugins;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.Plugins;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// Browse view of the plugin catalog beside the installed plugins in the Options dialog. Installed and
/// catalog content are independent: a failed catalog load never hides installed plugins.
/// </summary>
public partial class OptionsDialogViewModel
{
    private readonly object marketplaceInstallQueueLock = new();
    private readonly Queue<MarketplaceInstallRequest> marketplaceInstallQueue = new();
    private bool marketplaceInstallWorkerActive;
    private IPluginMarketplaceService? marketplaceService;
    private CancellationTokenSource? marketplaceLifetime;
    private IReadOnlyList<MarketplacePluginItem> allMarketplaceItems = [];
    private bool marketplaceLoaded;
    private bool marketplaceLoadInProgress;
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
            if (marketplaceLoadInProgress)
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

    /// <summary>Catalog packages waiting for the single install worker, in the order they were requested.</summary>
    public IReadOnlyList<MarketplacePluginItem> QueuedMarketplaceInstalls { get; private set; } = [];

    public bool HasQueuedMarketplaceInstalls => QueuedMarketplaceInstalls.Count > 0;

    public string QueuedMarketplaceInstallsSummary => HasQueuedMarketplaceInstalls
        ? LocalizationService.Current.Format(TextKeys.PluginInstallQueueSummary, QueuedMarketplaceInstalls.Count)
        : string.Empty;

    [ObservableProperty] private bool isMarketplaceBrowseSelected;

    [ObservableProperty] private bool isMarketplaceLoading;

    [ObservableProperty] private string marketplaceStatusMessage = string.Empty;

    [ObservableProperty] private string marketplaceFilterText = string.Empty;

    [ObservableProperty] private MarketplacePluginItem? selectedMarketplacePlugin;

    public event EventHandler<string>? MarketplaceInstallFailed;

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
        if (!marketplaceLoaded && !marketplaceLoadInProgress)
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
        if (!marketplaceLoaded && !marketplaceLoadInProgress)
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

        var request = EnqueueMarketplaceInstall(service, item, lifetimeToken, connectionLost, cancellationToken);
        if (request is null)
        {
            return;
        }

        await request.Completion.Task;

        RefreshFilteredMarketplacePlugins(keepSelection: true);
        OnPropertyChanged(nameof(HasAvailableMarketplaceUpdates));
        UpdateAllPluginsCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Adds one install request to the single worker queue; an item already queued or installing is ignored.</summary>
    private MarketplaceInstallRequest? EnqueueMarketplaceInstall(IPluginMarketplaceService service,
        MarketplacePluginItem item, CancellationToken lifetimeToken, CancellationToken connectionLost,
        CancellationToken cancellationToken)
    {
        MarketplaceInstallRequest request;
        bool startWorker;
        lock (marketplaceInstallQueueLock)
        {
            if (item.IsBusy || !item.CanInstallOrUpdate)
            {
                return null;
            }

            item.BeginInstall();
            request = new MarketplaceInstallRequest(service, item, lifetimeToken, connectionLost, cancellationToken,
                Math.Max(0, PluginInstallRetryCount));
            marketplaceInstallQueue.Enqueue(request);
            startWorker = !marketplaceInstallWorkerActive;
            marketplaceInstallWorkerActive = true;
        }

        item.StatusMessage = LocalizationService.Current.Get(TextKeys.PluginInstallQueued);
        UpdateMarketplaceInstallQueueState();
        if (startWorker)
        {
            _ = ProcessMarketplaceInstallQueueAsync();
        }

        return request;
    }

    /// <summary>Installs queued packages one at a time; a failed attempt is requeued at the end until its retries run out.</summary>
    private async Task ProcessMarketplaceInstallQueueAsync()
    {
        while (true)
        {
            MarketplaceInstallRequest request;
            lock (marketplaceInstallQueueLock)
            {
                if (marketplaceInstallQueue.Count == 0)
                {
                    marketplaceInstallWorkerActive = false;
                    return;
                }

                request = marketplaceInstallQueue.Dequeue();
            }
            UpdateMarketplaceInstallQueueState();

            if (request.CancellationToken.IsCancellationRequested)
            {
                CancelMarketplaceInstallRequest(request);
                continue;
            }

            if (request.Delay > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(request.Delay, request.CancellationToken);
                }
                catch (OperationCanceledException)
                {
                    CancelMarketplaceInstallRequest(request);
                    continue;
                }
            }

            await RunMarketplaceInstallAttemptAsync(request);
        }
    }

    private async Task RunMarketplaceInstallAttemptAsync(MarketplaceInstallRequest request)
    {
        var item = request.Item;
        item.StatusMessage = request.Attempt == 0
            ? LocalizationService.Current.Get(TextKeys.PluginDownloading)
            : LocalizationService.Current.Format(TextKeys.PluginInstallRetrying, request.Attempt, request.RetryCount);

        try
        {
            var result = await request.Service.StageInstallAsync(item.Release!, request.CancellationToken);
            if (request.CancellationToken.IsCancellationRequested)
            {
                CancelMarketplaceInstallRequest(request);
                return;
            }

            if (result.IsSuccess)
            {
                if (result.Status == PluginInstallOperationStatus.Installed &&
                    RefreshAfterMarketplaceInstallAsync is { } refresh)
                {
                    try
                    {
                        await refresh(request.LifetimeToken);
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException ||
                                                      !request.LifetimeToken.IsCancellationRequested)
                    {
                        Trace.TraceError("Could not refresh installed plug-ins: {0}", exception.GetType().Name);
                        PluginScanFailed = true;
                    }
                }

                item.ApplyResult(result);
                request.Completion.TrySetResult();
                return;
            }

            RequeueOrFinishFailedAttempt(request, result);
        }
        catch (OperationCanceledException) when (request.CancellationToken.IsCancellationRequested)
        {
            CancelMarketplaceInstallRequest(request);
        }
        catch (Exception exception)
        {
            Trace.TraceError("Could not install a Marketplace plug-in: {0}", exception.GetType().Name);
            RequeueOrFinishFailedAttempt(request, null, exception);
        }
    }

    private void RequeueOrFinishFailedAttempt(MarketplaceInstallRequest request, PluginInstallResult? result,
        Exception? exception = null)
    {
        if (request.CancellationToken.IsCancellationRequested)
        {
            CancelMarketplaceInstallRequest(request);
            return;
        }

        if (request.Attempt < request.RetryCount)
        {
            RequeueMarketplaceInstallRequest(request);
            return;
        }

        if (result is not null)
        {
            request.Item.ApplyResult(result);
        }
        else
        {
            request.Item.ApplyFailure(LocalizationService.Current.Format(
                TextKeys.PluginInstallFailedDetail, exception is null ? string.Empty : LocalizationService.Current.DescribeException(exception)));
        }

        CompleteMarketplaceInstallFailure(request);
    }

    private void RequeueMarketplaceInstallRequest(MarketplaceInstallRequest request)
    {
        request.Attempt++;
        request.Delay = TimeSpan.FromMilliseconds(250 * (1 << Math.Min(request.Attempt - 1, 4)));
        request.Item.StatusMessage = LocalizationService.Current.Format(
            TextKeys.PluginInstallRetryWaiting, request.Attempt, request.RetryCount);
        lock (marketplaceInstallQueueLock)
        {
            marketplaceInstallQueue.Enqueue(request);
        }
        UpdateMarketplaceInstallQueueState();
    }

    private void CancelMarketplaceInstallRequest(MarketplaceInstallRequest request)
    {
        if (request.ConnectionLost.IsCancellationRequested && !request.LifetimeToken.IsCancellationRequested)
        {
            request.Item.ApplyFailure(LocalizationService.Current.Get(TextKeys.MarketplaceNetworkRequired));
            CompleteMarketplaceInstallFailure(request);
            return;
        }
        request.Item.StatusMessage = string.Empty;
        request.Item.IsBusy = false;
        request.Completion.TrySetResult();
    }

    private void CompleteMarketplaceInstallFailure(MarketplaceInstallRequest request)
    {
        if (!request.LifetimeToken.IsCancellationRequested)
        {
            var message = request.Item.ErrorMessage;
            MarketplaceInstallFailed?.Invoke(this, string.IsNullOrWhiteSpace(message)
                ? LocalizationService.Current.Get(TextKeys.PluginInstallFailed)
                : message);
        }

        request.Completion.TrySetResult();
    }

    private void UpdateMarketplaceInstallQueueState()
    {
        MarketplacePluginItem[] queued;
        lock (marketplaceInstallQueueLock)
        {
            queued = marketplaceInstallQueue.Select(request => request.Item).ToArray();
        }

        QueuedMarketplaceInstalls = queued;
        OnPropertyChanged(nameof(QueuedMarketplaceInstalls));
        OnPropertyChanged(nameof(HasQueuedMarketplaceInstalls));
        OnPropertyChanged(nameof(QueuedMarketplaceInstallsSummary));
    }

    private sealed class MarketplaceInstallRequest(
        IPluginMarketplaceService service,
        MarketplacePluginItem item,
        CancellationToken lifetimeToken,
        CancellationToken connectionLost,
        CancellationToken cancellationToken,
        int retryCount)
    {
        public IPluginMarketplaceService Service { get; } = service;

        public MarketplacePluginItem Item { get; } = item;

        public CancellationToken LifetimeToken { get; } = lifetimeToken;

        public CancellationToken ConnectionLost { get; } = connectionLost;

        public CancellationToken CancellationToken { get; } = cancellationToken;

        public int RetryCount { get; } = retryCount;

        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Attempt { get; set; }

        public TimeSpan Delay { get; set; }
    }

    /// <summary>Loads the catalog once, or force-refreshes it; a failure keeps the installed list untouched.</summary>
    public async Task LoadMarketplaceAsync(bool forceRefresh, CancellationToken cancellationToken = default)
    {
        if (marketplaceService is null || marketplaceLoadInProgress)
        {
            return;
        }

        forceRefresh |= marketplaceNeedsRefresh;
        marketplaceNeedsRefresh = false;
        marketplaceLoadInProgress = true;
        MarketplaceStatusMessage = string.Empty;
        marketplaceCatalogIsEmpty = false;
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, marketplaceLifetime?.Token ?? default);
        using var onlineCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            linkedCancellation.Token, marketplaceConnectionLost);
        var token = onlineCancellation.Token;
        try
        {
            var snapshot = await marketplaceService.LoadAsync(forceRefresh, cached =>
            {
                if (cached is not null)
                {
                    ApplyCatalogSnapshot(cached);
                    marketplaceLoaded = true;
                }

                IsMarketplaceLoading = CanUseMarketplaceNetwork() && cached is null && allMarketplaceItems.Count == 0;
            }, linkedCancellation.Token, token);
            token.ThrowIfCancellationRequested();
            ApplyCatalogSnapshot(snapshot);
            marketplaceLoaded = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Trace.TraceError("Could not fetch the Marketplace catalog: {0}", exception.GetType().Name);
            MarketplaceStatusMessage = LocalizationService.Current.Get(TextKeys.PluginCatalogFailure);
        }
        finally
        {
            marketplaceLoadInProgress = false;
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

    /// <summary>Loads the catalog for the browse count and repository states.</summary>
    private void EnsureMarketplaceSnapshot()
    {
        if ((!ShowPluginsSettingsSection && !ShowPluginListSection) ||
            marketplaceLoaded || marketplaceLoadInProgress || marketplaceService is null)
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
        var filter = MarketplaceFilterText;
        var matches = string.IsNullOrWhiteSpace(filter) || browseItems.Length == 0
            ? null
            : marketplaceService?.SearchPackages(filter);
        var filtered = browseItems
            .Where(item => matches?.Contains((item.Package.SourceUri, item.PackageId)) ?? item.MatchesFilter(filter))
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
            CancelQueuedMarketplaceInstalls();
            marketplaceLifetime?.Dispose();
            marketplaceLifetime = null;
        }
    }

    /// <summary>Completes every waiting request so the commands awaiting them return when Options closes.</summary>
    private void CancelQueuedMarketplaceInstalls()
    {
        MarketplaceInstallRequest[] pending;
        lock (marketplaceInstallQueueLock)
        {
            pending = marketplaceInstallQueue.ToArray();
            marketplaceInstallQueue.Clear();
        }

        foreach (var request in pending)
        {
            CancelMarketplaceInstallRequest(request);
        }

        UpdateMarketplaceInstallQueueState();
    }
}

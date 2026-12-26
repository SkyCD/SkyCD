using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Core.Localization;
using SkyCD.SDK.Plugins;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Presentation.Plugins;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// Split button of the plugin page: Enable or Disable is the primary action, Uninstall sits behind the dropdown,
/// and the marketplace pane shows Install with the same dropdown. Uninstall deletes files and therefore runs
/// immediately after an explicit confirmation; Enable/Disable stay pending until the dialog is accepted.
/// </summary>
public partial class OptionsDialogViewModel
{
    private IPluginPackageUninstaller? pluginUninstaller;
    private IExternalPluginRemovalService? externalPluginRemoval;
    private Action<string>? pluginFolderOpener;
    private OptionsPluginItem? pluginActionSource;
    public Func<string, Task<bool>>? ConfirmPluginUninstallAsync { get; set; }
    public Func<string, Task>? ShowPluginUninstallUnavailableAsync { get; set; }

    /// <summary>Lets the view play the row removal before the item leaves the installed list.</summary>
    public Func<OptionsPluginItem, Task>? AnimatePluginRemovalAsync { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPluginActionAlert))]
    private string pluginActionAlertMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRunSelectedPluginPrimaryAction))]
    [NotifyPropertyChangedFor(nameof(CanUninstallSelectedPlugin))]
    private bool isPluginActionBusy;

    public bool HasPluginActionAlert => !string.IsNullOrWhiteSpace(PluginActionAlertMessage);

    public bool CanRunSelectedPluginPrimaryAction =>
        !IsPluginActionBusy && (SelectedPlugin is { IsAvailable: true } || CanRevealPluginUninstallExplanation);

    private bool CanRevealPluginUninstallExplanation =>
        SelectedPlugin is { IsAvailable: false } && IsSelectedPluginUninstallBlocked;

    public bool ShowPluginUninstallUnavailableMessage =>
        HasPluginUninstallUnavailableMessage && !CanRevealPluginUninstallExplanation;

    /// <summary>
    /// Uninstall is offered for catalog-owned files and for plugins installed outside the catalog below a scan
    /// root. Bundled plugins keep the explanation that SkyCD does not manage them.
    /// </summary>
    public bool CanUninstallSelectedPlugin => !IsPluginActionBusy && SelectedPlugin switch
    {
        { CanBeUninstalled: true } => true,
        { IsExternalInstall: true } => externalPluginRemoval is not null,
        _ => false
    };

    /// <summary>Explains why a bundled plugin outside the scan roots cannot be removed and where its files live.</summary>
    public string PluginUninstallUnavailableMessage => IsSelectedPluginUninstallBlocked
        ? SelectedPlugin switch
        {
            { PluginFolder: { } folder } => LocalizationService.Current.Format(
                TextKeys.PluginUninstallNotManagedFolder, folder),
            _ => LocalizationService.Current.Get(TextKeys.PluginUninstallNotManaged)
        }
        : string.Empty;

    private bool IsSelectedPluginUninstallBlocked => SelectedPlugin switch
    {
        { CanBeUninstalled: true } => false,
        { IsExternalInstall: true } => externalPluginRemoval is null,
        _ => true
    };

    public bool HasPluginUninstallUnavailableMessage =>
        !string.IsNullOrWhiteSpace(PluginUninstallUnavailableMessage);

    public bool HasSelectedPluginFolder => SelectedPlugin?.HasPluginFolder == true;

    public bool HasPluginFileActions =>
        ShowPluginUninstallUnavailableMessage || CanRevealPluginUninstallExplanation && HasSelectedPluginFolder ||
        SelectedPlugin is { IsExternalInstall: true, HasPluginFolder: true };

    public string PluginPrimaryActionLabel => SelectedPlugin is { IsAvailable: false } plugin
        ? plugin.AvailabilityLabel
        : LocalizationService.Current.Get(SelectedPlugin is { IsEnabled: true }
            ? TextKeys.PluginDisableAction : TextKeys.PluginEnableAction);

    public string[] PluginPrimaryActionSizingLabels =>
    [
        LocalizationService.Current.Get(TextKeys.PluginEnableAction),
        LocalizationService.Current.Get(TextKeys.PluginDisableAction),
        LocalizationService.Current.Get(TextKeys.PluginUnavailable),
        LocalizationService.Current.Get(TextKeys.PluginIncompatible)
    ];

    public string PluginPrimaryActionToolTip => SelectedPlugin is { IsAvailable: false } plugin
        ? plugin.AvailabilityLabel
        : LocalizationService.Current.Get(SelectedPlugin is { IsEnabled: true }
            ? TextKeys.PluginEnabledActionToolTip : TextKeys.PluginDisabledActionToolTip);

    /// <summary>Attaches the uninstaller used by the dropdown action of both plugin panes.</summary>
    public void SetPluginUninstaller(IPluginPackageUninstaller uninstaller)
    {
        pluginUninstaller = uninstaller ?? throw new ArgumentNullException(nameof(uninstaller));
    }

    /// <summary>Attaches the fallback used for plugins that were installed outside the catalog.</summary>
    public void SetExternalPluginRemoval(IExternalPluginRemovalService? service)
    {
        externalPluginRemoval = service;
        NotifyPluginActionChanged();
    }

    /// <summary>Attaches the host's file manager so the blocked-uninstall message has an actionable folder.</summary>
    public void SetPluginFolderOpener(Action<string>? opener) => pluginFolderOpener = opener;

    [RelayCommand]
    private async Task RunSelectedPluginPrimaryActionAsync()
    {
        if (!CanRunSelectedPluginPrimaryAction || SelectedPlugin is not { } plugin)
        {
            return;
        }

        if (!plugin.IsAvailable)
        {
            if (ShowPluginUninstallUnavailableAsync is { } showExplanation)
            {
                await showExplanation(PluginUninstallUnavailableMessage);
            }

            return;
        }

        plugin.IsEnabled = !plugin.IsEnabled;
    }

    [RelayCommand]
    private async Task RequestPluginUninstallAsync()
    {
        if (IsPluginActionBusy || !CanUninstallSelectedPlugin || SelectedPlugin is not { } plugin)
        {
            return;
        }

        if (TryBlockUninstallForEnabledDependent(plugin))
        {
            return;
        }

        await ConfirmAndUninstallPluginAsync(plugin.Id, plugin.Name, plugin.CanBeUninstalled);
    }

    /// <summary>Mirrors the disable safeguard: an enabled dependent would lose its dependency.</summary>
    private bool TryBlockUninstallForEnabledDependent(OptionsPluginItem plugin)
    {
        if (Plugins.FirstOrDefault(item => item.IsEnabled &&
                item.RequiredPluginIds.Contains(plugin.Id, StringComparer.OrdinalIgnoreCase)) is not { } dependent)
        {
            return false;
        }

        PluginActionAlertMessage = LocalizationService.Current.Format(
            TextKeys.PluginUninstallDependencyInUse, plugin.Name, dependent.Name);
        return true;
    }

    [RelayCommand]
    private async Task RequestMarketplacePluginUninstallAsync()
    {
        if (SelectedMarketplacePlugin is { CanUninstall: true, InstalledPluginId: { } pluginId } item)
        {
            await ConfirmAndUninstallPluginAsync(pluginId, item.Title, isCatalogOwned: true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenSelectedPluginFolder))]
    private void OpenSelectedPluginFolder()
    {
        if (SelectedPlugin?.PluginFolder is { } folder)
        {
            pluginFolderOpener?.Invoke(folder);
        }
    }

    private bool CanOpenSelectedPluginFolder() =>
        SelectedPlugin?.PluginFolder is { Length: > 0 } folder && Directory.Exists(folder);

    /// <summary>Deletes the plugin only after the user confirmed the destructive consequence.</summary>
    private async Task ConfirmAndUninstallPluginAsync(string pluginId, string displayName, bool isCatalogOwned)
    {
        if (IsPluginActionBusy || ConfirmPluginUninstallAsync is not { } confirm ||
            (externalPluginRemoval is null && (!isCatalogOwned || pluginUninstaller is null)))
        {
            return;
        }

        var installedSelection = SelectedPlugin;
        var marketplaceSelection = SelectedMarketplacePlugin;
        var prompt = LocalizationService.Current.Format(
            isCatalogOwned ? TextKeys.PluginUninstallConfirmation : TextKeys.PluginUninstallExternalConfirmation,
            displayName);
        IsPluginActionBusy = true;
        PluginActionAlertMessage = string.Empty;
        try
        {
            if (!await confirm(prompt) || ConfirmPluginUninstallAsync != confirm ||
                !ReferenceEquals(SelectedPlugin, installedSelection) ||
                !ReferenceEquals(SelectedMarketplacePlugin, marketplaceSelection))
            {
                return;
            }

            // Deletion is not cancellable halfway: a cancelled recursive delete would leave partial files.
            if (isCatalogOwned && pluginUninstaller is { } uninstaller)
            {
                var result = await uninstaller.UninstallAsync(pluginId, CancellationToken.None);
                if (result.IsSuccess)
                {
                    await ApplyUninstalledPluginAsync(pluginId);
                    return;
                }

                // The catalog receipt can disappear between listing and uninstalling; the external path then
                // owns whatever files remain.
                if (result.FailureReason != PluginInstallFailureReason.NotCatalogOwned ||
                    externalPluginRemoval is null)
                {
                    PluginActionAlertMessage = LocalizationService.Current.Format(TextKeys.PluginUninstallFailed,
                        displayName, DescribeUninstallFailure(result.FailureReason));
                    return;
                }
            }

            if (externalPluginRemoval is { } removal)
            {
                var outcome = await removal.RemoveAsync(pluginId, CancellationToken.None);
                await ApplyExternalRemovalResultAsync(displayName, pluginId, outcome);
            }
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(GetType(), "uninstall", exception);
            PluginActionAlertMessage = LocalizationService.Current.Format(TextKeys.PluginUninstallFailed,
                displayName, LocalizationService.Current.DescribeException(exception));
        }
        finally
        {
            IsPluginActionBusy = false;
        }
    }

    private async Task ApplyExternalRemovalResultAsync(string displayName, string pluginId, ExternalPluginRemovalResult outcome)
    {
        switch (outcome.Status)
        {
            case ExternalPluginRemovalStatus.Removed:
                await ApplyUninstalledPluginAsync(pluginId);
                break;
            case ExternalPluginRemovalStatus.FilesAlreadyGone:
                await ApplyUninstalledPluginAsync(pluginId);
                PluginActionAlertMessage = LocalizationService.Current.Format(
                    TextKeys.PluginUninstallExternalFilesAlreadyGone, displayName);
                break;
            case ExternalPluginRemovalStatus.FilesLeftBehind:
                await ApplyUninstalledPluginAsync(pluginId);
                PluginActionAlertMessage = LocalizationService.Current.Format(
                    TextKeys.PluginUninstallExternalFilesLeftBehind, displayName,
                    outcome.Folder ?? string.Empty);
                break;
            case ExternalPluginRemovalStatus.FilesKept:
                PluginActionAlertMessage = outcome.Folder is { Length: > 0 } folder
                    ? LocalizationService.Current.Format(TextKeys.PluginUninstallExternalFilesKept, displayName,
                        folder)
                    : LocalizationService.Current.Format(TextKeys.PluginUninstallExternalFilesKeptUnknown,
                        displayName);
                break;
            case ExternalPluginRemovalStatus.FilesUnlocated:
                PluginActionAlertMessage = LocalizationService.Current.Format(
                    TextKeys.PluginUninstallExternalFilesUnlocated, displayName);
                break;
            default:
                PluginActionAlertMessage = LocalizationService.Current.Format(TextKeys.PluginUninstallFailed,
                    displayName, DescribeUninstallFailure(outcome.FailureReason));
                break;
        }
    }

    // The dialog keeps its own plugin instances; the folder is gone, so the item and its pressed state must go too.
    private async Task ApplyUninstalledPluginAsync(string pluginId)
    {
        pendingPluginStates.Remove(pluginId);
        disabledPluginIds.Remove(pluginId);

        var installed = Plugins.FirstOrDefault(plugin =>
            string.Equals(plugin.Id, pluginId, StringComparison.OrdinalIgnoreCase));
        if (installed is not null)
        {
            if (AnimatePluginRemovalAsync is { } animate)
            {
                try
                {
                    await animate(installed);
                }
                catch (Exception)
                {
                    // The files are already deleted; a failed visual transition must not keep the row listed.
                }
            }

            // Move selection off the row before the list drops it, so the ListBox keeps the new choice
            // instead of clearing SelectedItem to null after its selected container disappears.
            if (ReferenceEquals(SelectedPlugin, installed))
            {
                SelectedPlugin = FilteredPlugins.FirstOrDefault(plugin => !ReferenceEquals(plugin, installed));
            }

            Plugins.Remove(installed);
            FilteredPlugins.Remove(installed);

            InfoMessage = LocalizationService.Current.Format(TextKeys.LoadedPluginS, Plugins.Count);
            NotifyPluginsPageChanged();
        }

        foreach (var item in allMarketplaceItems.Where(item =>
                     string.Equals(item.InstalledPluginId, pluginId, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            item.ApplyResult(PluginInstallResult.Success(PluginInstallState.NotInstalled(pluginId)));
        }

        RefreshFilteredMarketplacePlugins(keepSelection: true);
        OnPropertyChanged(nameof(HasAvailableMarketplaceUpdates));
        UpdateAllPluginsCommand.NotifyCanExecuteChanged();

        // Discovery keeps its snapshot until the host rescans the plugin root; the list itself stays as is.
        PluginUninstalled?.Invoke(this, pluginId);
    }

    private static string DescribeUninstallFailure(PluginInstallFailureReason reason) => reason switch
    {
        PluginInstallFailureReason.InvalidPluginId => LocalizationService.Current.Get(TextKeys.PluginUninstallInvalidId),
        PluginInstallFailureReason.UnsafeInstallPath =>
            LocalizationService.Current.Get(TextKeys.PluginUninstallUnsafePath),
        PluginInstallFailureReason.NotCatalogOwned =>
            LocalizationService.Current.Get(TextKeys.PluginUninstallNotCatalogOwned),
        _ => LocalizationService.Current.Get(TextKeys.PluginUninstallFilesInUse)
    };

    private void NotifyPluginActionChanged()
    {
        OnPropertyChanged(nameof(PluginPrimaryActionLabel));
        OnPropertyChanged(nameof(PluginPrimaryActionToolTip));
        OnPropertyChanged(nameof(CanRunSelectedPluginPrimaryAction));
        OnPropertyChanged(nameof(CanUninstallSelectedPlugin));
        OnPropertyChanged(nameof(PluginUninstallUnavailableMessage));
        OnPropertyChanged(nameof(HasPluginUninstallUnavailableMessage));
        OnPropertyChanged(nameof(ShowPluginUninstallUnavailableMessage));
        OnPropertyChanged(nameof(HasSelectedPluginFolder));
        OnPropertyChanged(nameof(HasPluginFileActions));
        OpenSelectedPluginFolderCommand.NotifyCanExecuteChanged();
    }

    private void OnPluginActionSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OptionsPluginItem.IsEnabled))
        {
            NotifyPluginActionChanged();
        }
    }

    /// <summary>
    /// Watches the selected plugin so the primary label follows Enable/Disable without extra hooks in the
    /// discovered-plugin pages.
    /// </summary>
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(SelectedPlugin))
        {
            if (pluginActionSource is not null)
            {
                pluginActionSource.PropertyChanged -= OnPluginActionSourceChanged;
            }

            pluginActionSource = SelectedPlugin;
            if (pluginActionSource is not null)
            {
                pluginActionSource.PropertyChanged += OnPluginActionSourceChanged;
            }

            NotifyPluginActionChanged();
        }
    }
}

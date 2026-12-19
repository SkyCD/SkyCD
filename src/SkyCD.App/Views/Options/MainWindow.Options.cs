using SkyCD.SDK.Properties;
using System;
using System.Collections.Generic;

using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SkyCD.App.Connectivity;
using DryIoc;
using Microsoft.Extensions.Logging;
using SkyCD.App.Icons;
using SkyCD.App.Marketplace;
using SkyCD.App.Plugins;
using SkyCD.Core.DependencyInjection;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Documents;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Plugin.Runtime.ExternalRuntimes;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.Plugins;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.App.Media;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.UI.Dialogs;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.Plugin.Runtime.Security;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    /// <summary>Serializes discovery passes: the runtime manager is not safe for concurrent scans.</summary>
    private readonly SemaphoreSlim pluginScanGate = new(1, 1);
    private readonly MimeTypeRegistry mimeTypeRegistry;
    private int mimeCatalogUpdateActive;

    private void OnOptionsRequested(object? sender, OptionsDialogRequestedEventArgs e) =>
        _ = RunUiActionAsync(() => OptionsRequestedAsync(e));

    internal Task ShowContributedOptionsAsync(string categoryId, Window owner) =>
        DataContext is MainWindowViewModel viewModel
            ? RunUiActionAsync(() => OptionsRequestedAsync(viewModel.CreateOptionsRequest(categoryId), owner))
            : Task.CompletedTask;

    private async Task OptionsRequestedAsync(OptionsDialogRequestedEventArgs e, Window? owner = null)
    {
        var options = LoadAppOptions();
        var pluginPath = options.PluginPath;
        var activePluginPath = pluginPath;

        e.Dialog.InitializePluginPath(pluginPath);
        e.Dialog.PluginInstallRetryCount = Math.Max(0, options.PluginInstallRetryCount);
        e.Dialog.SetPluginRepositories(options.PluginRepositorySources);
        e.Dialog.SetStatusVariants(statusVariantRepository.GetOrdered());
        e.Dialog.SetCustomProperties(options.CustomProperties);
        e.Dialog.SetRequiredFieldRules(options.RequiredFieldRules);
        e.Dialog.SetMimeTypes(mimeTypeRegistry, options.MimeTypeMappings ?? []);
        e.Dialog.SetMimeCatalogUpdate(
            async (title, message) => await QuestionDialog.AskAsync(title, message, QuestionButtons.YesNo,
                icon: QuestionIcon.Question) == QuestionResult.Yes,
            async (title, message) =>
            {
                await QuestionDialog.AskAsync(title, message, QuestionButtons.Ok, icon: QuestionIcon.Information);
            },
            () => ScheduleMimeCatalogUpdateAsync(e.Dialog));
        e.Dialog.SetDetailsColumns(DataContext is MainWindowViewModel mainViewModel
            ? mainViewModel.GetDetailsColumnSettings()
            : options.Browser.DetailsColumns);
        LoadScanOptionsIntoDialog(e.Dialog, options);
        e.Dialog.SetMediaEjectionSupported(mediaEjector.IsPlatformSupported);
        e.Dialog.SetPluginConfigurations(ServiceProvider.Resolve<PluginConfigurationManager>(),
            PluginConfigurationTimeout, pluginManager.Plugins.Select(static plugin => plugin.Id));
        if (DataContext is MainWindowViewModel toolbarViewModel)
        {
            e.Dialog.SetToolbarCustomization(
                toolbarViewModel.CreateToolbarCustomizationTargets(ToolbarIconResolver.Resolve), toolbarViewModel.ActiveToolbarId);
        }
        e.Dialog.IsInstalledSectionExpanded = options.IsInstalledSectionExpanded;
        e.Dialog.IsMarketplaceSectionExpanded = options.IsMarketplaceSectionExpanded;
        e.Dialog.SetPluginMarketplace(pluginMarketplaceService);
        e.Dialog.SetInstalledPluginSearch(pluginManager.SearchInstalledPluginIds);
        e.Dialog.SetPluginUninstaller(pluginUninstaller);
        e.Dialog.SetRuntimeService(ServiceProvider.Resolve<ExternalRuntimeService>());
        e.Dialog.SetExternalPluginRemoval(externalPluginRemoval);
        e.Dialog.RefreshAfterMarketplaceInstallAsync = cancellationToken =>
        {
            var path = appOptionsRepository.GetOrCreateAppOptions().PluginPath;
            activePluginPath = path;
            return e.Dialog.ReloadPluginsAsync(
                path,
                (scannedPath, token) => ScanPluginsAsync(e.Dialog, scannedPath, token, refreshRuntimeConsumers: true),
                cancellationToken);
        };
        e.Dialog.SetPluginFolderOpener(OpenPluginFolder);
        // Discovery is the dialog's only slow dependency: it runs off the UI thread on commit only.
        e.Dialog.SetPluginPathScanner((scannedPath, cancellationToken) =>
        {
            activePluginPath = scannedPath;
            return ScanPluginsAsync(e.Dialog, scannedPath, cancellationToken);
        });
        var dialog = new OptionsWindow
        {
            DataContext = e.Dialog
        };
        e.Dialog.SetPluginPathBrowser(() => RunUiActionAsync(() =>
            e.Dialog.BrowsePluginPathAsync(path => PickPluginFolderAsync(dialog, path))));
        string? pendingCatalogPassword = null;
        dialog.ChangeCatalogPasswordButton.Click += async (_, _) =>
        {
            var password = await new CatalogPasswordWindow(AppUiKeys.CatalogPasswordTitle,
                AppUiKeys.CatalogPasswordSetPrompt, UiKeys.Save).ShowDialog<string?>(dialog);
            if (password is not null)
            {
                pendingCatalogPassword = password;
            }
        };
        e.Dialog.SetPluginDependencyPrompt(async (title, message) =>
            await QuestionDialog.AskAsync(title, message, icon: QuestionIcon.Question) == QuestionResult.Yes);
        e.Dialog.SetDeleteConfirmation(async (title, message) =>
            await QuestionDialog.AskAsync(title, message, QuestionButtons.YesNo, icon: QuestionIcon.Warning) == QuestionResult.Yes);

        void OnResetStatusVariantsRequested(object? sender, EventArgs args) =>
            _ = RunUiActionAsync(() => ResetStatusVariantsRequestedAsync(sender));

        void OnResetScanExclusionRulesRequested(object? sender, EventArgs args) =>
            _ = RunUiActionAsync(() => ResetScanExclusionRulesRequestedAsync(sender));

        var optionsOpen = true;
        void OnMarketplaceConnectionChanged(object? sender, EventArgs args) => Dispatcher.UIThread.Post(() =>
        {
            if (optionsOpen)
            {
                _ = RunUiActionAsync(() => e.Dialog.SetMarketplaceConnectionAsync(NetworkAvailability.Current.ConnectionLost));
            }
        });

        NetworkAvailability.Current.ChangedState += OnMarketplaceConnectionChanged;
        e.Dialog.RefreshPluginsRequested += OnRefreshPluginsRequested;
        void OnPluginUninstalled(object? sender, string pluginId)
        {
            if (sender is not OptionsDialogViewModel dialogVm)
            {
                return;
            }

            // The row already left the list; only the live runtime has to forget the removed plug-in.
            _ = RunUiActionAsync(() => RescanPluginRuntimeAfterUninstallAsync(dialogVm, activePluginPath, pluginId));
        }

        e.Dialog.PluginUninstalled += OnPluginUninstalled;
        e.Dialog.ResetStatusVariantsRequested += OnResetStatusVariantsRequested;
        e.Dialog.ResetScanExclusionRulesRequested += OnResetScanExclusionRulesRequested;
        e.Dialog.ToolbarLayoutApplied += OnOptionsToolbarLayoutApplied;
        try
        {
            await e.Dialog.SetMarketplaceConnectionAsync(NetworkAvailability.Current.ConnectionLost);
            var requestedCategory = string.IsNullOrWhiteSpace(e.PreselectCategoryId)
                ? options.OptionsCategoryId
                : e.PreselectCategoryId;
            e.Dialog.RestoreSettingCategory(requestedCategory);

            bool? accepted = false;
            try
            {
                var dialogOwner = owner ?? this;
                dialog.FitToOwnerScreen(dialogOwner);
                var closed = dialog.ShowDialog<bool?>(dialogOwner);
                _ = e.Dialog.LoadInstalledPluginsAsync(token => LoadInstalledPluginSnapshotAsync(e.Dialog, token));
                accepted = await closed;
            }
            finally
            {
                e.Dialog.CompleteLanguageSelection(accepted == true);
            }
            if (accepted == true)
            {
                var pluginStates = e.Dialog.Plugins
                    .Select(static plugin => (plugin.Id, plugin.IsEnabled))
                    .ToArray();
                var repositorySources = e.Dialog.GetPluginRepositories();

                options.CustomProperties = e.Dialog.GetCustomProperties();
                options.RequiredFieldRules = e.Dialog.GetRequiredFieldRules();
                options.MimeTypeMappings = e.Dialog.GetMimeTypeOverrides();
                options.PluginPath = e.Dialog.PluginPath;
                options.PluginInstallRetryCount = e.Dialog.PluginInstallRetryCount;
                options.PluginRepositorySources = repositorySources.Count == 0 ? null : repositorySources.ToList();
                options.Language = e.Dialog.SelectedLanguage.CultureCode;
                options.OptionsCategoryId = e.Dialog.SelectedSettingCategory?.Id;
                options.IsInstalledSectionExpanded = e.Dialog.IsInstalledSectionExpanded;
                options.IsMarketplaceSectionExpanded = e.Dialog.IsMarketplaceSectionExpanded;
                options.Browser.DetailsColumns = e.Dialog.GetDetailsColumns().ToList();
                if (DataContext is MainWindowViewModel currentToolbar)
                {
                    currentToolbar.SaveToolbarSettings(options);
                }

                SaveScanOptionsFromDialog(e.Dialog, options);
                SaveAppOptions(options);
                if (pendingCatalogPassword is not null)
                {
                    await SaveCatalogPasswordAsync(pendingCatalogPassword);
                    CatalogPropertyProtection.DefaultPassword = pendingCatalogPassword;
                    if (DataContext is MainWindowViewModel { HasLockedCatalogProperties: false })
                    {
                        CatalogPropertyProtection.NextSavePassword = pendingCatalogPassword;
                    }
                }

                mimeTypeRegistry.SetOverrides(options.MimeTypeMappings);
                await ApplyPluginRepositorySourcesAsync(repositorySources);
                statusVariantRepository.ReplaceAll(e.Dialog.GetStatusVariants());
                scanExclusionRuleRepository.ReplaceAll(e.Dialog.GetScanExclusionRules());
                // A marketplace install staged in this dialog is invisible to discovery until it is applied, so
                // the availability refresh below would otherwise miss a plugin installed without a restart.
                try
                {
                    await pluginRuntimeSynchronizer.ApplyPendingInstallsAsync();
                }
                catch (Exception exception)
                {
                    // A broken package must not crash the app from the options workflow; the remaining
                    // settings still apply and the failed install keeps its state for the plugin list.
                    logger.LogWarning(exception, "Applying staged plugin installs failed; the active plugin set is unchanged.");
                }
                await pluginScanGate.WaitAsync();
                try
                {
                    pluginManager.SavePluginEnabledStates(pluginStates);
                    SyncPluginRuntimeState();
                }
                finally
                {
                    pluginScanGate.Release();
                }
                ApplyLanguage(options.Language);
                RefreshNetworkStatusIndicator();
                if (DataContext is MainWindowViewModel vm)
                {
                    vm.SetStatusVariants(statusVariantRepository.GetOrdered());
                    vm.ApplyDetailsColumnSettings(options.Browser.DetailsColumns);
                }

                // Trigger UI refresh to apply new language
                InvalidateVisual();
            }
            else
            {
                if (options.IsInstalledSectionExpanded != e.Dialog.IsInstalledSectionExpanded ||
                    options.IsMarketplaceSectionExpanded != e.Dialog.IsMarketplaceSectionExpanded)
                {
                    var currentOptions = LoadAppOptions();
                    currentOptions.IsInstalledSectionExpanded = e.Dialog.IsInstalledSectionExpanded;
                    currentOptions.IsMarketplaceSectionExpanded = e.Dialog.IsMarketplaceSectionExpanded;
                    SaveAppOptions(currentOptions);
                }

                // A rescan performed while the dialog was open changed live plugin state; put the stored
                // folder back so Cancel leaves the running app on the persisted path.
                await e.Dialog.RevertPluginPathPreviewAsync();
            }

            e.Complete(accepted == true, e.Dialog.PluginPath, e.Dialog.SelectedLanguage.Name);
        }
        finally
        {
            optionsOpen = false;
            NetworkAvailability.Current.ChangedState -= OnMarketplaceConnectionChanged;
            e.Dialog.SetPluginPathBrowser(null);
            e.Dialog.SetPluginPathScanner(null);
            e.Dialog.SetExternalPluginRemoval(null);
            e.Dialog.SetPluginFolderOpener(null);
            e.Dialog.RefreshAfterMarketplaceInstallAsync = null;
            e.Dialog.RefreshPluginsRequested -= OnRefreshPluginsRequested;
            e.Dialog.PluginUninstalled -= OnPluginUninstalled;
            e.Dialog.ResetStatusVariantsRequested -= OnResetStatusVariantsRequested;
            e.Dialog.ResetScanExclusionRulesRequested -= OnResetScanExclusionRulesRequested;
            e.Dialog.ToolbarLayoutApplied -= OnOptionsToolbarLayoutApplied;
        }
    }

    private async Task ApplyPluginRepositorySourcesAsync(IReadOnlyList<string> sources)
    {
        try
        {
            await pluginMarketplaceService.ApplyRepositorySourcesAsync(sources
                .Select(static url => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null)
                .OfType<Uri>()
                .ToArray());
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Failed to apply plugin repository sources.");
        }
    }

    private void OnOptionsToolbarLayoutApplied(object? sender, ToolbarLayoutAppliedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.ApplyToolbarLayouts(e.Layouts);
        }
    }

    private void LoadScanOptionsIntoDialog(OptionsDialogViewModel dialog, AppOptionsDocument options)
    {
        dialog.SetScanOptions(new ScanSettingsSnapshot(
            options.SkipSymbolicLinks,
            options.HiddenSystemFilePolicy,
            options.SkipRecycleBins,
            options.SkipWellKnownSystemFolders,
            options.SkipEmptyFolders,
            options.SkipOnlineOnlyCloudFiles,
            options.IncludeMetadata,
            options.ShowScanErrorsAfterScan,
            options.SaveScanErrorsToComments,
            options.EjectMediaAfterScan,
            options.ActivateMainWindowAfterScan,
            options.PlaySoundAfterScan,
            options.ScanConcurrencyMode,
            options.ScanConcurrencyManualWorkers,
            options.ScanConcurrencyCpuSharePercent,
            options.ScanConcurrencyLoadShrinkPercent,
            options.ScanConcurrencyLoadSuspendPercent));
        dialog.SetScanExclusionRules(scanExclusionRuleRepository.GetOrdered());
    }

    private void SaveScanOptionsFromDialog(OptionsDialogViewModel dialog, AppOptionsDocument options)
    {
        var scanSettings = dialog.GetScanOptions();
        options.SkipSymbolicLinks = scanSettings.SkipSymbolicLinks;
        options.HiddenSystemFilePolicy = scanSettings.HiddenSystemFilePolicy;
        options.SkipRecycleBins = scanSettings.SkipRecycleBins;
        options.SkipWellKnownSystemFolders = scanSettings.SkipWellKnownSystemFolders;
        options.SkipEmptyFolders = scanSettings.SkipEmptyFolders;
        options.SkipOnlineOnlyCloudFiles = scanSettings.SkipOnlineOnlyCloudFiles;
        options.IncludeMetadata = scanSettings.IncludeMetadata;
        options.ShowScanErrorsAfterScan = scanSettings.ShowScanErrorsAfterScan;
        options.SaveScanErrorsToComments = scanSettings.SaveScanErrorsToComments;
        options.EjectMediaAfterScan = scanSettings.EjectMediaAfterScan;
        options.ActivateMainWindowAfterScan = scanSettings.ActivateMainWindowAfterScan;
        options.PlaySoundAfterScan = scanSettings.PlaySoundAfterScan;
        options.ScanConcurrencyMode = scanSettings.ScanConcurrencyMode;
        options.ScanConcurrencyManualWorkers = scanSettings.ScanConcurrencyManualWorkers;
        options.ScanConcurrencyCpuSharePercent = scanSettings.ScanConcurrencyCpuSharePercent;
        options.ScanConcurrencyLoadShrinkPercent = scanSettings.ScanConcurrencyLoadShrinkPercent;
        options.ScanConcurrencyLoadSuspendPercent = scanSettings.ScanConcurrencyLoadSuspendPercent;
    }

    private static async Task<string?> PickPluginFolderAsync(OptionsWindow owner, string? startFolder)
    {
        IStorageFolder? suggestedStartLocation = null;
        if (!string.IsNullOrEmpty(startFolder))
        {
            try
            {
                suggestedStartLocation = await owner.StorageProvider.TryGetFolderFromPathAsync(startFolder);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // A folder the storage provider cannot open only leaves the picker on its default location.
            }
        }

        var picked = await ModalStoragePicker.OpenFolderAsync(owner, new FolderPickerOpenOptions
        {
            Title = LocalizationService.Current.Get(TextKeys.SelectPlugInDirectory),
            AllowMultiple = false,
            SuggestedStartLocation = suggestedStartLocation
        });
        return picked.FirstOrDefault()?.TryGetLocalPath();
    }

    private void OpenPluginFolder(string folder)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            // A missing file manager handler must not crash Options; the message still shows the path.
            logger.LogWarning(exception, "Could not open the plugin folder {Folder}.", folder);
        }
    }

    private void OnRefreshPluginsRequested(object? sender, EventArgs e)
    {
        if (sender is not OptionsDialogViewModel dialogVm)
        {
            return;
        }

        // Plugin actions only announce that the folder contents changed; the dialog owns the scan.
        _ = RunUiActionAsync(() => dialogVm.ReloadPluginsAsync());
    }

    private async Task ResetStatusVariantsRequestedAsync(object? sender)
    {
        if (sender is not OptionsDialogViewModel dialogVm)
        {
            return;
        }

        var confirmed = await ShowResetPromptAsync(AppUiKeys.ResetStatusesTitle, AppUiKeys.ResetStatusesConfirmation);
        if (!confirmed)
        {
            return;
        }

        dialogVm.SetStatusVariants(statusVariantRepository.CreateDefaultEntries()
            .OrderBy(static status => status.Name, StringComparer.OrdinalIgnoreCase));
    }

    private async Task ResetScanExclusionRulesRequestedAsync(object? sender)
    {
        if (sender is not OptionsDialogViewModel dialogVm)
        {
            return;
        }

        var confirmed = await ShowResetPromptAsync(AppUiKeys.ResetRulesTitle, AppUiKeys.ResetRulesConfirmation);
        if (!confirmed)
        {
            return;
        }

        dialogVm.SetScanExclusionRules(scanExclusionRuleRepository.CreateDefaultEntries()
            .OrderBy(static rule => rule.IsInclude)
            .ThenBy(static rule => rule.Pattern, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// One plugin discovery pass for the Options dialog. The walk and metadata reads run off the UI
    /// thread; the dialog list and pages are rebuilt on the UI thread afterwards. The dialog's token
    /// cancels the pass when a newer commit supersedes it or the dialog closes.
    /// </summary>
    private async Task ScanPluginsAsync(
        OptionsDialogViewModel dialogVm,
        string pluginPath,
        CancellationToken cancellationToken,
        bool refreshRuntimeConsumers = false,
        bool reloadInstalledList = true,
        string? removedPluginId = null)
    {
        try
        {
            await pluginScanGate.WaitAsync(cancellationToken);
            try
            {
                if (removedPluginId is not null)
                {
                    pluginManager.RemovePluginDescriptor(removedPluginId);
                }

                // Discovery and persistence run off-thread. The runtime swap and plugin callbacks
                // stay on the UI thread with the collection and settings pages they feed.
                var discovery = await Task.Run(
                    () => pluginRuntimeSynchronizer.BuildDiscovery(pluginPath, cancellationToken),
                    cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                var descriptors = await pluginManager.ApplyDiscoveryAsync(discovery, cancellationToken);
                // Persistence may have finished after cancellation. Cancel must still restore this path.
                dialogVm.MarkPluginPathScanned(pluginPath);

                // Discovery builds fresh capability instances, so the host APIs are re-injected before the
                // contributed Options pages use them — otherwise a page like Locations fails with a plugin
                // error every time the list refreshes.
                pluginRuntimeSynchronizer.ReinjectHostApis();
                if (refreshRuntimeConsumers)
                {
                    RefreshPluginRuntimeConsumers(ServiceProvider.Resolve<FileFormatManager>());
                }

                if (reloadInstalledList)
                {
                    await PopulateInstalledPluginsAsync(dialogVm, discovery.Discovered, descriptors, cancellationToken);
                }

                var configurationManager = ServiceProvider.Resolve<PluginConfigurationManager>();
                dialogVm.SetPluginConfigurations(configurationManager, PluginConfigurationTimeout);
                dialogVm.SetMimeTypes(mimeTypeRegistry);
            }
            finally
            {
                pluginScanGate.Release();
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Refreshing the plugin list failed; the Options dialog remains usable.");
            throw;
        }
    }

    private async Task RescanPluginRuntimeAfterUninstallAsync(
        OptionsDialogViewModel dialogVm, string pluginPath, string pluginId)
    {
        try
        {
            await ScanPluginsAsync(dialogVm, pluginPath, CancellationToken.None,
                refreshRuntimeConsumers: true, reloadInstalledList: false, removedPluginId: pluginId);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Refreshing the plugin runtime after uninstall failed; the Options dialog remains usable.");
        }
    }

    private async Task ScheduleMimeCatalogUpdateAsync(OptionsDialogViewModel dialog)
    {
        if (backgroundServices is null || Interlocked.CompareExchange(ref mimeCatalogUpdateActive, 1, 0) != 0)
        {
            return;
        }

        var attached = new TaskCompletionSource<IAsyncDisposable>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var registration = await backgroundServices.AttachTaskAsync(new MimeCatalogUpdateTask(
                mimeTypeRegistry,
                pluginManager.AvailablePlugins,
                LoadAppOptions,
                SaveAppOptions,
                dialog,
                desktopStatusBar,
                logger,
                () =>
                {
                    Interlocked.Exchange(ref mimeCatalogUpdateActive, 0);
                    _ = attached.Task.ContinueWith(
                        static done => _ = done.Result.DisposeAsync().AsTask(),
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                }));
            attached.TrySetResult(registration);
        }
        catch (Exception exception)
        {
            attached.TrySetCanceled();
            Interlocked.Exchange(ref mimeCatalogUpdateActive, 0);
            logger.LogWarning(exception, "Scheduling the MIME type update failed.");
        }
    }

    private async Task LoadInstalledPluginSnapshotAsync(OptionsDialogViewModel dialogVm, CancellationToken cancellationToken)
    {
        await pluginScanGate.WaitAsync(cancellationToken);
        try
        {
            await PopulateInstalledPluginsAsync(dialogVm, pluginManager.AvailablePlugins, descriptors: null, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Loading the installed plugin list for Options failed.");
            throw;
        }
        finally
        {
            pluginScanGate.Release();
        }
    }

    private async Task PopulateInstalledPluginsAsync(
        OptionsDialogViewModel dialogVm,
        IReadOnlyCollection<DiscoveredPlugin> discovered,
        IReadOnlyList<PluginDocument>? descriptors,
        CancellationToken cancellationToken)
    {
        var plugins = await Task.Run(() =>
        {
            var discoveredById = discovered.ToDictionary(static plugin => plugin.Id, StringComparer.OrdinalIgnoreCase);
            var pluginRoots = pluginInstaller.GetPluginRoots();
            var installStates = pluginMarketplaceService.GetInstallStates();
            return (descriptors ?? pluginManager.GetPluginDescriptors())
                .Select(descriptor =>
                    CreateOptionsPluginItem(descriptor, discoveredById, installStates, pluginRoots))
                .OrderBy(static plugin => plugin.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        dialogVm.CapturePluginStates();
        dialogVm.SetPlugins(plugins);
        var runtimeService = ServiceProvider.Resolve<ExternalRuntimeService>();
        var providerTypes = await Task.Run(() => discovered.SelectMany(plugin =>
        {
            try
            {
                return runtimeService.ReadRequirements(plugin.AssemblyLocation).Select(requirement => requirement.ProviderType).ToArray();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Reading runtime requirements for plugin {PluginId} failed.", plugin.Id);
                return Array.Empty<Type>();
            }
        }).ToArray(), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        dialogVm.SetRuntimeRequirements(providerTypes);
    }

    /// <summary>
    /// Combines the persisted descriptor (enabled state, stale plugins) with the freshly discovered
    /// assembly metadata so the Additional Info tab can show links, version, size and update source.
    /// </summary>
    /// <summary>Render size of the plugin bitmaps in the installed list rows.</summary>
    private const int PluginListIconSize = 32;

    /// <summary>Render size of the plugin bitmap in the details header.</summary>
    private const int PluginDetailsIconSize = 48;

    private static OptionsPluginItem CreateOptionsPluginItem(
        PluginDocument descriptor,
        IReadOnlyDictionary<string, DiscoveredPlugin> discoveredById,
        IReadOnlyDictionary<string, PluginInstallState> installStates,
        IReadOnlyList<string> pluginRoots)
    {
        discoveredById.TryGetValue(descriptor.Id, out var discovered);

        var authorName = discovered?.Author?.Name ?? descriptor.Author?.Name;
        var version = discovered is null ? descriptor.Version : discovered.Version.ToString();
        var persistedIcon = PluginIconKey.TryDecodePersisted(descriptor.IconPng);
        // A receipt-backed active install is the only folder the catalog uninstaller may delete. Discovery
        // state and enabled preference play no part: an unavailable catalog install stays removable.
        var canBeUninstalled = installStates.TryGetValue(descriptor.Id, out var installState) &&
                               installState.ActiveVersion is { Length: > 0 };
        var pluginFolder = ResolvePluginFolder(discovered, descriptor);
        // Bundled plugins live outside the scanned roots and keep the "cannot be removed here" explanation.
        var isExternalInstall = !canBeUninstalled && IsExternalPluginFolder(pluginFolder, pluginRoots);
        return new OptionsPluginItem(
            discovered?.Name ?? descriptor.Name,
            string.IsNullOrWhiteSpace(authorName) ? LocalizationService.Current.Get(TextKeys.UnknownAuthor) : authorName,
            $"{descriptor.Id} v{version}",
            isEnabled: descriptor.IsEnabled,
            id: descriptor.Id,
            authorUrl: discovered?.Author?.Url ?? descriptor.Author?.Url,
            description: discovered?.Description ?? descriptor.Description,
            primaryExtension: discovered?.PrimaryExtension ?? descriptor.PrimaryExtension,
            projectUrl: discovered?.ProjectUrl ?? descriptor.ProjectUrl,
            version: version,
            capabilityType: ResolveCapabilityType(discovered),
            sizeBytes: PluginFolderSize.TryComputeBytes(discovered?.AssemblyLocation),
            updateSource: ResolveUpdateSource(descriptor.Id, discovered, installStates),
            icon: discovered?.GetIconNearest(PluginDetailsIconSize) ?? persistedIcon,
            listIcon: discovered?.GetIconNearest(PluginListIconSize) ?? persistedIcon,
            canBeUninstalled: canBeUninstalled,
            pluginFolder: pluginFolder,
            isExternalInstall: isExternalInstall)
        {
            IsAvailable = discovered is not null,
            IsHostIncompatible = descriptor.IsHostIncompatible,
            RequiredPluginIds = discovered is null
                ? []
                : discovered.RequiredPluginIds
                    .Concat(discovered.RequiredProviderIds)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray()
        };
    }

    /// <summary>
    /// Folder that holds the plugin files. A loaded plugin reports its assembly location; a skipped or
    /// missing one falls back to the folder recorded by the last successful discovery.
    /// </summary>
    private static string? ResolvePluginFolder(DiscoveredPlugin? discovered, PluginDocument descriptor)
    {
        if (discovered?.AssemblyLocation is { Length: > 0 } assemblyLocation)
        {
            return Path.GetDirectoryName(assemblyLocation);
        }

        return string.IsNullOrWhiteSpace(descriptor.InstallFolder) ? null : descriptor.InstallFolder;
    }

    /// <summary>
    /// A plugin whose folder is below a scan root was installed outside the catalog. A descriptor without any
    /// recorded folder cannot describe a bundled plugin, which always reports where its assembly lives.
    /// </summary>
    private static bool IsExternalPluginFolder(string? pluginFolder, IReadOnlyList<string> pluginRoots)
    {
        if (string.IsNullOrWhiteSpace(pluginFolder))
        {
            return true;
        }

        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        string folder;
        try
        {
            folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(pluginFolder));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                              or PathTooLongException)
        {
            return false;
        }

        return pluginRoots.Any(root =>
        {
            var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            return folder.Equals(fullRoot, comparison) ||
                   folder.StartsWith(fullRoot + Path.DirectorySeparatorChar, comparison);
        });
    }

    private static string? ResolveCapabilityType(DiscoveredPlugin? plugin)
    {
        if (plugin is null || plugin.Capabilities.Count == 0)
        {
            return null;
        }

        return string.Join(", ", plugin.Capabilities
            .Select(static capability => capability.GetType().Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static name => name, StringComparer.OrdinalIgnoreCase));
    }

    private static PluginUpdateSource? ResolveUpdateSource(
        string pluginId,
        DiscoveredPlugin? discovered,
        IReadOnlyDictionary<string, PluginInstallState> installStates)
    {
        if (discovered is null)
        {
            return null;
        }

        return installStates.TryGetValue(pluginId, out var state) &&
               state.Status != PluginInstallOperationStatus.NotInstalled
            ? PluginUpdateSource.Marketplace
            : PluginUpdateSource.PluginFolder;
    }

    private static async Task<bool> ShowResetPromptAsync(string titleKey, string questionKey)
    {
        var localization = LocalizationService.Current;
        return await QuestionDialog.AskAsync(localization.Get(titleKey), localization.Get(questionKey),
            icon: QuestionIcon.Warning) == QuestionResult.Yes;
    }
}

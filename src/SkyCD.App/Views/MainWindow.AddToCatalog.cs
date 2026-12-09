using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using SkyCD.App.Connectivity;
using SkyCD.App.InternetSources;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Presentation.Accounts;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Exceptions;
using SkyCD.Presentation.Operations;
using SkyCD.Presentation.Scanning;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.UI.Localization;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private void TrackAddingDialog(AddingProgressDialogViewModel progressVm) => openAddingDialogs.Add(progressVm);

    private void UntrackAddingDialog(AddingProgressDialogViewModel progressVm) => openAddingDialogs.Remove(progressVm);

    /// <summary>
    /// Leaves the log open on errors or when the caller requests it.
    /// </summary>
    private void FinishAddingDialog(AddingProgressDialogViewModel progressVm, AddingProgressWindow progressDialog,
        bool keepLogOpen = false)
    {
        progressVm.FlushPendingReports();
        progressVm.FinishCancellation();
        UntrackAddingDialog(progressVm);
        progressDialog.ClearTaskbarProgress();

        if (keepLogOpen || progressVm.HasErrors)
        {
            progressVm.IsCloseMode = true;
            return;
        }

        progressDialog.Close();
    }

    private void OnAddToListRequested(object? sender, EventArgs e) =>
        _ = RunUiActionAsync(AddToListRequestedAsync);

    private async Task AddToListRequestedAsync()
    {
        if (DataContext is MainWindowViewModel vm)
        {
            await ShowAddToListDialogAsync(vm);
        }
    }

    private void OnWindowDragOver(object? sender, DragEventArgs e)
    {
        var canAccept = DataContext is MainWindowViewModel { IsCatalogInteractionEnabled: true } && HasDropPayload(e);
        e.DragEffects = canAccept ? DragDropEffects.Copy : DragDropEffects.None;
        if (canAccept)
        {
            UpdateDropFeedback(e);
        }
        else
        {
            ClearDropFeedback(clearDragDrives: false);
        }

        e.Handled = true;
    }

    private void OnWindowDragLeave(object? sender, DragEventArgs e)
    {
        ClearDropFeedback(clearDragDrives: true);
        e.Handled = true;
    }

    private void OnWindowDrop(object? sender, DragEventArgs e) =>
        _ = RunUiActionAsync(() => WindowDropAsync(e));

    private async Task WindowDropAsync(DragEventArgs e)
    {
        e.Handled = true;

        // The destination must follow the pointer, not whatever the tree selection happens to be
        // when the dialog is confirmed.
        UpdateDropFeedback(e);
        var destination = dropDestination;
        var (paths, text) = ReadDropPayload(e);
        ClearDropFeedback(clearDragDrives: false);

        if (DataContext is not MainWindowViewModel { IsCatalogInteractionEnabled: true } vm)
        {
            dragDrives = null;
            return;
        }

        // Drive enumeration can stall on network volumes; never run it on the UI thread (#1060).
        var drives = dragDrives ??= await Task.Run(() => mediaDriveProvider.GetSupportedDrives());
        dragDrives = null;
        var sources = DropSourceResolver.Resolve(paths, text, drives);
        if (sources.Count == 0)
        {
            return;
        }

        await ShowAddToListDialogAsync(vm, sources, destination, drives);
    }

    private static bool HasDropPayload(DragEventArgs e) =>
        (e.DataTransfer.TryGetFiles()?.Any(item => item is IStorageFolder) ?? false) ||
        DropSourceResolver.TryResolveUrl(e.DataTransfer.TryGetText()) is not null;

    private static (IReadOnlyList<DroppedPath> Paths, string? Text) ReadDropPayload(DragEventArgs e)
    {
        var paths = (e.DataTransfer.TryGetFiles() ?? [])
            .Select(item => new DroppedPath(item.TryGetLocalPath() ?? string.Empty, item is IStorageFolder))
            .Where(item => !string.IsNullOrWhiteSpace(item.Path))
            .ToList();
        return (paths, e.DataTransfer.TryGetText());
    }

    /// <summary>
    /// Highlights the container under the pointer and records it as the drop parent. Containers are
    /// tree nodes and folder-like browser items; over anything else the drop lands on the library root.
    /// </summary>
    private void UpdateDropFeedback(DragEventArgs e)
    {
        Control? container = null;
        var destination = DropDestination.LibraryRoot;

        var hit = this.InputHitTest(e.GetPosition(this)) as Visual;
        if (hit is not null)
        {
            if (IsWithin(hit, MainTreeView) &&
                FindAncestor<CatalogTreeItem>(hit) is { DataContext: BrowserTreeNode node } treeItem)
            {
                container = treeItem;
                destination = DropDestination.FromTreeNode(node.Key, node.Title);
            }
            else if (IsWithin(hit, MainBrowserItemsView) &&
                     FindAncestor<ListBoxItem>(hit) is { DataContext: CatalogDocument document } listItem &&
                     DropDestination.FromCatalogItem(document.Id, document.DisplayName, document.Type) is { } itemDestination)
            {
                container = listItem;
                destination = itemDestination;
            }
        }

        if (!ReferenceEquals(dropTargetContainer, container))
        {
            dropTargetContainer?.Classes.Remove("drop-target");
            dropTargetContainer = container;
            container?.Classes.Add("drop-target");
        }

        dropDestination = destination;
        // The chip names the implicit parent only when no visible container is highlighted.
        DropHint.IsVisible = container is null;
    }

    private void ClearDropFeedback(bool clearDragDrives)
    {
        dropTargetContainer?.Classes.Remove("drop-target");
        dropTargetContainer = null;
        dropDestination = DropDestination.LibraryRoot;
        DropHint.IsVisible = false;
        if (clearDragDrives)
        {
            dragDrives = null;
        }
    }

    private static bool IsWithin(Visual? visual, Visual? ancestor)
    {
        var current = visual;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = current.GetVisualParent();
        }

        return false;
    }

    private async Task ShowAddToListDialogAsync(
        MainWindowViewModel vm,
        IReadOnlyList<DroppedSource>? droppedSources = null,
        DropDestination? dropDestination = null,
        IReadOnlyList<MediaDriveInfo>? initialDrives = null)
    {
        var targetParent = dropDestination ?? (vm.SelectedTreeNode is { } node
            ? DropDestination.FromTreeNode(node.Key, node.Title)
            : DropDestination.LibraryRoot);
        var savedSelection = LoadAppOptions();
        var accounts = pluginManager.GetCapabilities<IAccountSession>();
        var liveInternetSources = pluginManager.Plugins
            .SelectMany(plugin => plugin.Capabilities.OfType<ILiveSource>()
                .Where(source => source.Type == LiveSourceType.InternetSource)
                .SelectMany(source => source.SupportedFolderTypes.Select(folderType =>
                    new AddToListInternetSource(source.SupportedFolderTypes.Count == 1 ? plugin.Name : folderType,
                        LiveSource: source, FolderType: folderType))))
            .ToArray();
        var liveCaptureSources = pluginManager.Plugins
            .SelectMany(plugin => plugin.Capabilities.OfType<ILiveSource>()
                .Where(source => source.Type == LiveSourceType.SourceFactory && source is not ISourceFactoryPluginCapability)
                .SelectMany(source => source.SupportedFolderTypes.Select(folderType =>
                    new AddToListCaptureSource(plugin.Id, source.SupportedFolderTypes.Count == 1 ? plugin.Name : folderType,
                        LiveSource: source, FolderType: folderType))))
            .ToArray();
        var dialogVm = new AddToListDialogViewModel(
            mediaDriveProvider,
            accountSessions: accounts,
            captureProviders: pluginManager.GetCapabilities<ISourceFactoryPluginCapability>(),
            deferDriveEnumeration: true,
            initialDrives: initialDrives,
            liveInternetSources: liveInternetSources,
            liveCaptureSources: liveCaptureSources)
        {
            CatalogPath = vm.CurrentCatalogPath,
            IsLoadingAccounts = accounts.Count > 0,
            IsLoadingLocations = true,
            DisconnectAccountFolder = vm.DisconnectInternetSourceAccount,
        };
        dialogVm.IsCatalogLocked = vm.HasLockedCatalogProperties;
        dialogVm.SetTargetParent(targetParent.ParentId, targetParent.DisplayName,
            vm.CanAddToCatalogParent(targetParent.ParentId));
        dialogVm.RestoreInternetProtocol(savedSelection.AddToListInternetProtocol);
        dialogVm.RestoreCaptureSource(savedSelection.AddToListCaptureProvider, savedSelection.AddToListCaptureKind);
        if (droppedSources is { Count: > 0 })
        {
            dialogVm.ApplyDroppedSources(droppedSources);
        }
        else
        {
            dialogVm.RestoreSourcePage(savedSelection.AddToListPage);
        }

        var dialog = new AddToListWindow
        {
            DataContext = dialogVm
        };

        dialogVm.PrepareCatalogSignInAsync = async () =>
            !vm.HasLockedCatalogProperties && ReferenceEquals(DataContext, vm) &&
            await EnsureActiveCatalogPasswordAsync(dialog) && ReferenceEquals(DataContext, vm);

        using var preparation = new CancellationTokenSource();
        var preparationToken = preparation.Token;
        dialog.Opened += (_, _) => _ = RunUiActionAsync(() => Task.WhenAll(LoadLocationsAsync(), LoadAccountsAsync()));
        dialog.Closed += (_, _) => preparation.Cancel();

        async Task LoadLocationsAsync()
        {
            try
            {
                var locations = await Task.Run(vm.GetLocationChoices, preparationToken);
                preparationToken.ThrowIfCancellationRequested();
                dialogVm.SetLocationChoices(locations);
            }
            finally
            {
                if (!preparationToken.IsCancellationRequested)
                {
                    dialogVm.IsLoadingLocations = false;
                }
            }
        }

        async Task LoadAccountsAsync()
        {
            if (!dialogVm.IsLoadingAccounts)
            {
                return;
            }

            var initialInternetSource = dialogVm.SelectedInternetSource;
            try
            {
                var folders = await Task.Run(
                    () => CatalogAccountReader.ReadAccountFolders(vm.GetAllCatalogEntries()), preparationToken);
                preparationToken.ThrowIfCancellationRequested();
                dialogVm.SetAccountFolderDescriptors(folders);
                await dialogVm.RefreshAccountsAsync(preparationToken);
            }
            finally
            {
                if (!preparationToken.IsCancellationRequested)
                {
                    dialogVm.IsLoadingAccounts = false;
                    if (droppedSources is not { Count: > 0 } && dialogVm.SelectedInternetSource == initialInternetSource)
                    {
                        dialogVm.RestoreInternetAccount(savedSelection.AddToListInternetAccount);
                    }

                    if (dialogVm.IsInternetSourceSection && !dialogVm.HasInternetSources)
                    {
                        dialogVm.RestoreSourcePage(null);
                    }
                    else if (dialogVm.IsSourceInternet && dialogVm.SelectedInternetSource is null)
                    {
                        dialogVm.SelectSourceCommand.Execute(nameof(AddToListSourceMode.Internet));
                    }
                }
            }
        }

        var accepted = await dialog.ShowDialog<bool?>(this);
        if (accepted != true)
        {
            dialogVm.ClearInternetSecrets();
            return;
        }

        if (vm.HasLockedCatalogProperties)
        {
            dialogVm.ClearInternetSecrets();
            return;
        }

        var needsPassword = dialogVm.IsSourceInternet &&
            (dialogVm.InternetCredentials.NeedsCatalogPassword ||
                !dialogVm.InternetCredentials.ManagesCredentials && !dialogVm.InternetCredentials.UseAnonymous) ||
            dialogVm.SelectedAccount?.Session is IHasSecretProperties && dialogVm.IsSourceFromAccount ||
            dialogVm.IsSourceCapture && (dialogVm.CaptureLiveSource as IHasSecretProperties ??
                dialogVm.SelectedCaptureProvider as IHasSecretProperties) is
            { SecretPropertiesNames.Length: > 0 };
        if (needsPassword)
        {
            var passwordReady = false;
            try
            {
                passwordReady = dialogVm.IsSourceInternet && !dialogVm.InternetCredentials.NeedsCatalogPassword
                    ? await EnsureCatalogPasswordAsync()
                    : await EnsureActiveCatalogPasswordAsync();
            }
            finally
            {
                if (!passwordReady)
                {
                    dialogVm.ClearInternetSecrets();
                }
            }

            if (!passwordReady)
            {
                return;
            }
        }

        var options = LoadAppOptions();
        options.AddToListPage = dialogVm.IsInternetSourceSection
            ? nameof(AddToListSourceMode.Internet)
            : dialogVm.SourceMode.ToString();
        if (dialogVm.IsInternetSourceSection)
        {
            options.AddToListInternetProtocol = dialogVm.InternetProtocol;
            options.AddToListInternetAccount = dialogVm.SelectedInternetAccountId;
        }

        if (dialogVm.IsSourceCapture)
        {
            options.AddToListCaptureProvider = dialogVm.SelectedCaptureOption?.ProviderId;
            options.AddToListCaptureKind = dialogVm.SelectedCaptureKind?.Id;
        }

        SaveAppOptions(options);

        var targetParentId = vm.ResolveAddToListParentId(dialogVm.TargetPlacement, dialogVm.TargetParentId);
        if (!vm.CanAddToCatalogParent(targetParentId))
        {
            return;
        }

        if (dialogVm.IsLiveInternetSource &&
            dialogVm.SelectedInternetSource is { LiveSource: { } liveInternet, FolderType: { } internetFolderType })
        {
            try
            {
                var sourceCatalogPath = dialogVm.CatalogPath ?? throw new SourceRecordImportException();
                await ServiceProvider.Resolve<CatalogServiceHost>().CreateSourceFolderAsync(liveInternet, sourceCatalogPath,
                    targetParentId, dialogVm.MediaName.Trim(), internetFolderType, dialogVm.AcceptedLiveInternetSettings,
                    physicalRoot: null, App.GetLiveSources(pluginManager), CancellationToken.None);
            }
            catch (Exception exception)
            {
                vm.StatusText = SecretSanitizer.Sanitize(exception.Message);
            }

            return;
        }

        if (dialogVm.SourceMode == AddToListSourceMode.CaptureSource)
        {
            var catalogPath = vm.CurrentCatalogPath;
            try
            {
                if (dialogVm.CaptureLiveSource is { } liveSource)
                {
                    var sourceCatalogPath = dialogVm.CatalogPath ?? throw new SourceRecordImportException();
                    var draft = dialogVm.CreateCaptureDraft();
                    var name = string.IsNullOrWhiteSpace(draft.Label)
                        ? dialogVm.CaptureSourceDisplayName
                        : draft.Label;
                    await ServiceProvider.Resolve<CatalogServiceHost>().CreateSourceFolderAsync(liveSource, sourceCatalogPath,
                        targetParentId, name, draft.KindId, draft.Settings, draft.DestinationFolder,
                        App.GetLiveSources(pluginManager), CancellationToken.None);
                    return;
                }

                var source = await dialogVm.AddCaptureSourceAsync();
                var captureParentId = (dialogVm.HasCaptureSetup ||
                    dialogVm.SelectedCaptureProvider is SkyCD.UI.Capture.ICaptureCatalogPlacement)
                    && dialogVm.CanTargetSelectedFolder ? dialogVm.TargetParentId
                    : null;
                if (!dialogVm.HasCaptureSetup && vm.CurrentCatalogPath == catalogPath && !string.IsNullOrWhiteSpace(source.CatalogFolder))
                {
                    await vm.EnsureCaptureFolderAsync(source.CatalogFolder, captureParentId, source.SourceId);
                }
            }
            catch (Exception ex)
            {
                vm.StatusText = SecretSanitizer.Sanitize(ex.Message);
            }

            return;
        }

        var account = dialogVm.SourceMode == AddToListSourceMode.FromAccount ? dialogVm.SelectedAccount : null;
        var accountConnector = account?.Session is IRemoteCatalogConnectorProvider provider
            ? provider.Connectors.FirstOrDefault(connector => connector.Scheme == account.Status.ProviderId)
            : null;
        if (dialogVm.SourceMode == AddToListSourceMode.FromAccount && account?.Status.IsConnected != true)
        {
            return;
        }

        if (account is not null && accountConnector is null)
        {
            try
            {
                var documents = AccountCatalogBuilder.BuildDocuments(account.Plan, targetParentId);
                await vm.AddImportedDocumentsAsync(documents, CancellationToken.None);
                vm.ShowTransientStatus(LocalizationService.Current.Format(TextKeys.Added, account.Plan.FolderName));
            }
            catch (Exception ex)
            {
                vm.StatusText = SecretSanitizer.Sanitize(ex.Message);
            }

            return;
        }

        if (dialogVm.SourceMode == AddToListSourceMode.Internet || accountConnector is not null)
        {
            var scanErrorOptions = LoadAppOptions();
            var scanTraversal = BuildScanTraversalOptions(ScanSourceProfile.Network);
            var existing = account is null ? null : CatalogAccountReader.ReadAccountFolders(vm.GetAllCatalogEntries())
                .Where(folder => folder.ProviderId == account.Status.ProviderId && folder.AccountKey == account.Status.AccountId)
                .Select(folder => vm.GetInternetSource(folder.FolderId))
                .FirstOrDefault(folder => folder is not null);
            var scanOptions = accountConnector is null
                ? dialogVm.CreateInternetScanOptions(targetParentId, scanTraversal, scanErrorOptions.IncludeMetadata)
                : new RemoteScanOptions(InternetSourceRefreshService.AccountAddress(accountConnector.Scheme, account!.Status.AccountId),
                    null, null, false,
                    string.IsNullOrWhiteSpace(dialogVm.MediaName) ? existing?.Name ?? account.Plan.FolderName : dialogVm.MediaName,
                    existing?.ParentId ?? targetParentId, includeExtendedInfo: false, scanTraversal)
                {
                    PreserveFileTransferPaths = true
                };
            dialogVm.ClearInternetSecrets();

            var scanner = new RemoteCatalogScanner(ServiceProvider.Resolve<IMediaTargetMetadataProvider>());
            var progressVm = new AddingProgressDialogViewModel(TimeProvider.System, logger: logger)
            {
                CanCancel = true,
                SourceKind = AddingProgressSourceKind.Internet
            };
            var progressDialog = new AddingProgressWindow
            {
                DataContext = progressVm
            };
            progressDialog.Show(this);
            TrackAddingDialog(progressVm);

            IReadOnlyList<ScanIssue> scanIssues = [];
            var scanCompleted = false;
            try
            {
                Task<CatalogScanResult> ScanAsync(CancellationToken token) =>
                    Task.Run(() => scanner.ScanDetailed(scanOptions, progressVm, token), token);

                var location = RemoteLocationParser.Parse(scanOptions.Address);
                var remoteConnector = RemoteCatalogProviderRegistry.Default.Get(location.Scheme);
                var scanResult = await NetworkAvailability.Current.RunWhenOnlineAsync(
                    token => RemoteCatalogScanner.RunWithAuthenticationAsync(remoteConnector, location, () => ScanAsync(token),
                        allowCredentialRequest: true, requestCredentials: false, token),
                    () => progressVm.ReportWarning(LocalizationService.Current.Get(TextKeys.NetworkScanWaiting)),
                    () =>
                    {
                        progressVm.ClearScanIssues();
                        progressVm.ReportInfo(LocalizationService.Current.Get(TextKeys.NetworkScanResumed));
                    },
                    progressVm.CancellationToken);
                progressVm.CancellationToken.ThrowIfCancellationRequested();
                progressVm.ReportScanStatistics(scanResult.Statistics);
                scanIssues = progressVm.GetScanIssues();
                var scannedDocuments = scanResult.Documents;
                var owner = existing?.Properties.GetValueOrDefault(InternetSourceRefreshSettings.OwnerKey) as string ?? existing?.Id;
                try
                {
                    await InternetSourceRefreshService.SaveConnectionAsync(scannedDocuments, scanOptions, progressVm.CancellationToken, owner);
                }
                catch (Exception) when (account is null && !progressVm.CancellationToken.IsCancellationRequested)
                {
                    scannedDocuments[0].Properties[InternetSourceRefreshSettings.ErrorKey] =
                        LocalizationService.Current.Get(UiKeys.InternetSourceSignInRequired);
                }

                progressVm.ReportStage(LocalizationService.Current.Get(TextKeys.PreparingDatabaseForModifications), stagePercentage: 100, overallPercentage: 80);
                progressVm.ReportInfo(LocalizationService.Current.Get(TextKeys.PreparingDatabaseForModifications));
                await Task.Delay(50, progressVm.CancellationToken);

                progressVm.ReportStage("Importing documents...", stagePercentage: null, overallPercentage: 90);
                progressVm.ReportInfo($"Importing {scannedDocuments.Count} catalog documents into library.");
                progressVm.CancellationToken.ThrowIfCancellationRequested();
                if (account is not null)
                {
                    var root = scannedDocuments[0];
                    root.Properties[CatalogAccountReader.ProviderKey] = account.Status.ProviderId;
                    root.Properties[CatalogAccountReader.KeyKey] = account.Status.AccountId;
                    root.Properties[CatalogAccountReader.DisplayNameKey] = account.Status.DisplayName;
                    root.Properties[CatalogAccountReader.ConnectedKey] = true;
                    if (pluginManager.AvailablePlugins.FirstOrDefault(plugin => plugin.Capabilities.Contains(account.Session))
                            ?.GetIconNearest(32) is { Length: > 0 } icon)
                    {
                        root.Properties["Icon"] = $"data:image/png;base64,{Convert.ToBase64String(icon)}";
                    }

                    if (existing is not null)
                    {
                        MagixCatalogMigration.MatchLegacyEntries(existing, scannedDocuments);
                    }
                }

                if (existing is not null)
                {
                    vm.CompleteInternetSourceRefresh(existing, DateTimeOffset.UtcNow, scannedDocuments, error: null);
                }
                else
                {
                    await vm.AddImportedDocumentsAsync(scannedDocuments, progressVm.CancellationToken, progressVm,
                        scanTraversal, scanErrorOptions.IncludeMetadata);
                }

                progressVm.CanCancel = false;

                if (scanErrorOptions.SaveScanErrorsToComments)
                {
                    vm.ApplyScanIssuesToComments(progressVm.GetScanIssues());
                }

                progressVm.ReportStage(LocalizationService.Current.Get(TextKeys.UpdatingIndexes), stagePercentage: 100, overallPercentage: 100);
                progressVm.ReportInfo(LocalizationService.Current.Get(TextKeys.UpdatingIndexes));
                await Task.Delay(50);

                scanCompleted = scanResult.Statistics.Failed == 0;
                vm.StatusText = LocalizationService.Current.Get(
                    scanCompleted ? TextKeys.Done : TextKeys.NetworkScanPartial);
                if (!scanCompleted)
                {
                    progressVm.ReportWarning(vm.StatusText);
                }
            }
            catch (OperationCanceledException)
            {
                vm.StatusText = LocalizationService.Current.Get(TextKeys.ScanCanceled);
                progressVm.ReportInfo(vm.StatusText);
            }
            catch (Exception ex)
            {
                var message = SecretSanitizer.Sanitize(ex.Message);
                progressVm.ReportError(message);
                vm.StatusText = message;
            }
            finally
            {
                FinishAddingDialog(progressVm, progressDialog);
            }

            if (scanCompleted)
            {
                ApplyScanCompletionEffects(scanErrorOptions, mediaSource: null);
            }

            if (scanErrorOptions.ShowScanErrorsAfterScan && scanIssues.Count > 0)
            {
                await new ScanIssuesWindow(scanIssues).ShowDialog(this);
            }

            return;
        }

        if (dialogVm.SourceMode == AddToListSourceMode.TitleOnly)
        {
            try
            {
                vm.AddTitleOnlyMedia(dialogVm.MediaName, targetParentId, dialogVm.SelectedLocationId);
            }
            catch (Exception ex)
            {
                vm.StatusText = ex.Message;
            }

            return;
        }

        if (dialogVm.SourceMode == AddToListSourceMode.Media)
        {
            var rootType = CatalogDocumentType.Media;

            var selectedDrivePath = dialogVm.SelectedDrive?.RootDirectory ?? dialogVm.SelectedDrive?.Name ?? string.Empty;

            var scanErrorOptions = LoadAppOptions();
            var scanTraversal = BuildScanTraversalOptions(ScanSourceClassifier.FromDrive(dialogVm.SelectedDrive));
            var scanOptions = new MediaScanOptions(
                DrivePathOrName: selectedDrivePath,
                MediaName: string.IsNullOrWhiteSpace(dialogVm.MediaName) ? dialogVm.SelectedDrive?.DisplayName : dialogVm.MediaName,
                TargetParentId: targetParentId,
                RootType: rootType,
                IncludeMediaInfo: dialogVm.IncludeMediaInfo,
                IncludeExtendedInfo: scanErrorOptions.IncludeMetadata,
                Traversal: scanTraversal,
                LocationId: dialogVm.SelectedLocationId);

            var scanner = new MediaCatalogScanner(mediaDriveProvider,
                mediaTargets: ServiceProvider.Resolve<IMediaTargetMetadataProvider>());
            var progressVm = new AddingProgressDialogViewModel(TimeProvider.System, logger: logger)
            {
                CanCancel = true,
                SourceKind = AddingProgressSourceKind.Media
            };
            var progressDialog = new AddingProgressWindow
            {
                DataContext = progressVm
            };
            progressDialog.Show(this);
            TrackAddingDialog(progressVm);

            IReadOnlyList<ScanIssue> scanIssues = [];
            var scanCompleted = false;
            try
            {
                var scanResult = await Task.Run(() => scanner.ScanDetailed(scanOptions, progressVm, progressVm.CancellationToken));
                progressVm.CancellationToken.ThrowIfCancellationRequested();
                progressVm.ReportScanStatistics(scanResult.Statistics);
                scanIssues = progressVm.GetScanIssues();
                var scannedDocuments = scanResult.Documents;

                progressVm.ReportStage(LocalizationService.Current.Get(TextKeys.PreparingDatabaseForModifications), stagePercentage: 100, overallPercentage: 60);
                progressVm.ReportInfo(LocalizationService.Current.Get(TextKeys.PreparingDatabaseForModifications));
                await Task.Delay(50, progressVm.CancellationToken);

                progressVm.ReportStage("Importing documents...", stagePercentage: null, overallPercentage: 80);
                progressVm.ReportInfo($"Importing {scannedDocuments.Count} catalog documents into library.");
                progressVm.CancellationToken.ThrowIfCancellationRequested();
                await vm.AddImportedDocumentsAsync(scannedDocuments, progressVm.CancellationToken, progressVm,
                    scanTraversal, scanErrorOptions.IncludeMetadata);
                progressVm.CanCancel = false;

                if (scanErrorOptions.SaveScanErrorsToComments)
                {
                    vm.ApplyScanIssuesToComments(progressVm.GetScanIssues());
                }

                progressVm.ReportStage(LocalizationService.Current.Get(TextKeys.UpdatingIndexes), stagePercentage: 100, overallPercentage: 100);
                progressVm.ReportInfo(LocalizationService.Current.Get(TextKeys.UpdatingIndexes));
                await Task.Delay(50);

                vm.StatusText = LocalizationService.Current.Get(TextKeys.Done);
                scanCompleted = true;
            }
            catch (OperationCanceledException)
            {
                vm.StatusText = LocalizationService.Current.Get(TextKeys.ScanCanceled);
                progressVm.ReportInfo(vm.StatusText);
            }
            catch (Exception ex)
            {
                progressVm.ReportError($"Failed to scan/add media: {ex.Message}", ex);
                vm.StatusText = ex.Message;
            }
            finally
            {
                FinishAddingDialog(progressVm, progressDialog);
            }

            if (scanCompleted)
            {
                ApplyScanCompletionEffects(scanErrorOptions, selectedDrivePath);
            }

            if (scanErrorOptions.ShowScanErrorsAfterScan && scanIssues.Count > 0)
            {
                await new ScanIssuesWindow(scanIssues).ShowDialog(this);
            }
            return;
        }

        if (dialogVm.SourceMode == AddToListSourceMode.Folder)
        {
            var rootType = dialogVm.TargetPlacement == AddToListTargetPlacement.NewMedia
                ? CatalogDocumentType.Media
                : CatalogDocumentType.Folder;

            var scanErrorOptions = LoadAppOptions();
            var scanTraversal = BuildScanTraversalOptions(ScanSourceClassifier.FromPath(dialogVm.SourceValue));
            var scanOptions = new FolderScanOptions(
                FolderPath: dialogVm.SourceValue,
                MediaName: string.IsNullOrWhiteSpace(dialogVm.MediaName) ? null : dialogVm.MediaName,
                TargetParentId: targetParentId,
                RootType: rootType,
                IncludeExtendedInfo: scanErrorOptions.IncludeMetadata,
                Traversal: scanTraversal);

            var scanner = new FolderCatalogScanner(mediaTargets: ServiceProvider.Resolve<IMediaTargetMetadataProvider>());
            var progressVm = new AddingProgressDialogViewModel(TimeProvider.System, logger: logger)
            {
                CanCancel = true,
                SourceKind = AddingProgressSourceKind.Folder
            };
            var progressDialog = new AddingProgressWindow
            {
                DataContext = progressVm
            };
            progressDialog.Show(this);
            TrackAddingDialog(progressVm);

            IReadOnlyList<ScanIssue> scanIssues = [];
            var scanCompleted = false;
            try
            {
                var scanResult = await Task.Run(() => scanner.ScanDetailed(scanOptions, progressVm, progressVm.CancellationToken));
                progressVm.CancellationToken.ThrowIfCancellationRequested();
                progressVm.ReportScanStatistics(scanResult.Statistics);
                scanIssues = progressVm.GetScanIssues();
                var scannedDocuments = scanResult.Documents;

                progressVm.ReportStage(LocalizationService.Current.Get(TextKeys.PreparingDatabaseForModifications), stagePercentage: 100, overallPercentage: 60);
                progressVm.ReportInfo(LocalizationService.Current.Get(TextKeys.PreparingDatabaseForModifications));
                await Task.Delay(50, progressVm.CancellationToken);

                progressVm.ReportStage("Importing documents...", stagePercentage: null, overallPercentage: 80);
                progressVm.ReportInfo($"Importing {scannedDocuments.Count} catalog documents into library.");
                progressVm.CancellationToken.ThrowIfCancellationRequested();
                await vm.AddImportedDocumentsAsync(scannedDocuments, progressVm.CancellationToken, progressVm,
                    scanTraversal, scanErrorOptions.IncludeMetadata);
                progressVm.CanCancel = false;

                if (scanErrorOptions.SaveScanErrorsToComments)
                {
                    vm.ApplyScanIssuesToComments(progressVm.GetScanIssues());
                }

                progressVm.ReportStage(LocalizationService.Current.Get(TextKeys.UpdatingIndexes), stagePercentage: 100, overallPercentage: 100);
                progressVm.ReportInfo(LocalizationService.Current.Get(TextKeys.UpdatingIndexes));
                await Task.Delay(50);

                vm.StatusText = LocalizationService.Current.Get(TextKeys.Done);
                scanCompleted = true;
            }
            catch (OperationCanceledException)
            {
                vm.StatusText = LocalizationService.Current.Get(TextKeys.ScanCanceled);
                progressVm.ReportInfo(vm.StatusText);
            }
            catch (Exception ex)
            {
                progressVm.ReportError($"Failed to scan/add folder: {ex.Message}", ex);
                vm.StatusText = ex.Message;
            }
            finally
            {
                FinishAddingDialog(progressVm, progressDialog);
            }

            if (scanCompleted)
            {
                ApplyScanCompletionEffects(scanErrorOptions, mediaSource: null);
            }

            if (scanErrorOptions.ShowScanErrorsAfterScan && scanIssues.Count > 0)
            {
                await new ScanIssuesWindow(scanIssues).ShowDialog(this);
            }
            return;
        }

        await ShowAddProgressAsync(dialogVm);

        vm.AddImportedItem(ResolveImportedName(dialogVm));
    }

    private async Task ShowAddProgressAsync(AddToListDialogViewModel addDialog)
    {
        var progressVm = new AddingProgressDialogViewModel(TimeProvider.System, logger: logger)
        {
            SourceKind = addDialog.SourceMode switch
            {
                AddToListSourceMode.Media => AddingProgressSourceKind.Media,
                AddToListSourceMode.Folder => AddingProgressSourceKind.Folder,
                AddToListSourceMode.Internet => AddingProgressSourceKind.Internet,
                _ => AddingProgressSourceKind.Generic
            }
        };
        var progressDialog = new AddingProgressWindow
        {
            DataContext = progressVm
        };

        progressDialog.Show(this);
        TrackAddingDialog(progressVm);
        try
        {
            var steps = BuildAddProgressSteps(addDialog);
            for (int i = 0; i < steps.Count; i++)
            {
                var (text, value) = steps[i];
                var stagePercent = (double)(i + 1) / steps.Count * 100;
                progressVm.ReportStage(text, stagePercentage: stagePercent, overallPercentage: value);
                progressVm.ReportInfo(text);
                await Task.Delay(140);
            }
        }
        finally
        {
            FinishAddingDialog(progressVm, progressDialog);
        }
    }

    private static IReadOnlyList<(string Text, int Value)> BuildAddProgressSteps(AddToListDialogViewModel addDialog)
    {
        return addDialog.SourceMode switch
        {
            AddToListSourceMode.Internet =>
            [
                (LocalizationService.Current.Get(TextKeys.ReadingDirectoryFromRemoteServer), 20),
                (LocalizationService.Current.Get(TextKeys.PreparingDatabaseForModifications), 55),
                (LocalizationService.Current.Get(TextKeys.UpdatingIndexes), 100)
            ],
            AddToListSourceMode.Folder =>
            [
                (LocalizationService.Current.Get(TextKeys.ReadingSourceFolder), 25),
                (LocalizationService.Current.Get(TextKeys.PreparingDatabaseForModifications), 60),
                (LocalizationService.Current.Get(TextKeys.UpdatingIndexes), 100)
            ],
            _ =>
            [
                (LocalizationService.Current.Get(TextKeys.ReadingMediaMetadata), 35),
                (LocalizationService.Current.Get(TextKeys.PreparingDatabaseForModifications), 70),
                (LocalizationService.Current.Get(TextKeys.UpdatingIndexes), 100)
            ]
        };
    }

    private ScanTraversalOptions BuildScanTraversalOptions(ScanSourceProfile? sourceProfile = null)
    {
        return ScanSettingsApplicator.BuildTraversalOptions(
            LoadAppOptions(),
            scanExclusionRuleRepository.GetOrdered(),
            sourceProfile);
    }

    /// <summary>
    /// Runs the completion actions the user enabled (eject, activate, sound) after a scan and its import
    /// finished successfully. Failures are logged inside the service and never disturb the finished scan.
    /// </summary>
    private void ApplyScanCompletionEffects(AppOptionsDocument options, string? mediaSource)
    {
        var settings = ScanCompletionSettings.FromOptions(options);
        if (!settings.HasAnyAction)
        {
            return;
        }

        scanCompletionService.Complete(settings, mediaSource);
    }

    private static string? ResolveImportedName(AddToListDialogViewModel dialogVm)
    {
        if (!string.IsNullOrWhiteSpace(dialogVm.MediaName))
        {
            return dialogVm.MediaName;
        }

        if (!string.IsNullOrWhiteSpace(dialogVm.SourceValue))
        {
            var value = dialogVm.SourceValue.Trim();
            return Path.GetFileName(value.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }

        return null;
    }
}

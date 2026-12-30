using SkyCD.Logging;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.Localization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using SkyCD.App.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Enum;

using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Scanning;
using SkyCD.Plugin.Host.Media;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Sources.Live;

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
        var sources = DropSourceResolver.Resolve(paths, text, drives, GetLiveInternetFolderTypes());
        if (sources.Count == 0)
        {
            return;
        }

        await ShowAddToListDialogAsync(vm, sources, destination, drives);
    }

    private bool HasDropPayload(DragEventArgs e) =>
        (e.DataTransfer.TryGetFiles()?.Any(item => item is IStorageFolder) ?? false) ||
        DropSourceResolver.TryResolveUrl(e.DataTransfer.TryGetText(), liveFolderTypes: GetLiveInternetFolderTypes()) is not null;

    private IReadOnlySet<string> GetLiveInternetFolderTypes() =>
        pluginManager.GetCapabilities<ILiveSourceCapability>()
            .Where(source => source is IInternetSourceCapability)
            .SelectMany(source => source.SupportedFolderTypes)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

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
        var generation = openCatalogState.Generation;
        var savedSelection = LoadAppOptions();
        var liveInternetSources = pluginManager.Plugins
            .SelectMany(plugin => plugin.Capabilities.OfType<ILiveSourceCapability>()
                .Where(source => source is IInternetSourceCapability)
                .SelectMany(source => source.SupportedFolderTypes.Select(folderType =>
                    new AddToListInternetSource(source.SupportedFolderTypes.Count == 1 ? plugin.Name : folderType,
                        LiveSource: source, FolderType: folderType,
                        Group: source.SupportedFolderTypes.Count > 1 ? plugin.Name : null))))
            .ToArray();
        var liveCaptureSources = pluginManager.Plugins
            .SelectMany(plugin => plugin.Capabilities.OfType<ILiveSourceCapability>()
                .Where(source => source is IFactorySourceCapability)
                .SelectMany(source => source.SupportedFolderTypes.Select(folderType =>
                    new AddToListCaptureSource(plugin.Id, source.SupportedFolderTypes.Count == 1 ? plugin.Name : folderType,
                        LiveSource: source, FolderType: folderType))))
            .ToArray();
        var dialogVm = new AddToListDialogViewModel(
            mediaDriveProvider,
            deferDriveEnumeration: true,
            initialDrives: initialDrives,
            liveInternetSources: liveInternetSources,
            liveCaptureSources: liveCaptureSources)
        {
            CatalogPath = vm.CurrentCatalogPath,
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

        var accepted = await dialog.ShowDialog<bool?>(this);
        if (accepted != true)
        {
            return;
        }

        if (vm.HasLockedCatalogProperties)
        {
            return;
        }

        var needsPassword = dialogVm.IsSourceCapture && dialogVm.CaptureSettingsNeedPassword;
        if (needsPassword && !await EnsureActiveCatalogPasswordAsync())
        {
            return;
        }

        var options = LoadAppOptions();
        options.AddToListPage = dialogVm.SourceMode.ToString();
        if (dialogVm.IsSourceInternet)
        {
            options.AddToListInternetProtocol = dialogVm.SelectedInternetSource?.FolderType;
        }

        if (dialogVm.IsSourceCapture)
        {
            options.AddToListCaptureProvider = dialogVm.SelectedCaptureOption?.ProviderId;
            options.AddToListCaptureKind = dialogVm.SelectedCaptureOption?.FolderType;
        }

        SaveAppOptions(options);

        var targetParentId = vm.ResolveAddToListParentId(dialogVm.TargetPlacement, dialogVm.TargetParentId);
        bool CanAddToTarget() =>
            generation == openCatalogState.Generation && ReferenceEquals(DataContext, vm) &&
            !vm.HasLockedCatalogProperties && vm.CanAddToCatalogParent(targetParentId);
        if (!CanAddToTarget())
        {
            return;
        }

        if (dialogVm.SourceMode == AddToListSourceMode.CaptureSource)
        {
            if (dialogVm.SelectedCaptureOption is not { } capture)
            {
                return;
            }

            try
            {
                var name = string.IsNullOrWhiteSpace(dialogVm.CaptureLabel)
                    ? dialogVm.CaptureSourceDisplayName
                    : dialogVm.CaptureLabel.Trim();
                await ServiceProvider.Resolve<CatalogServiceHost>().CreateSourceFolderAsync(capture.LiveSource, generation,
                    targetParentId, name, capture.FolderType, dialogVm.CaptureSettings, dialogVm.CaptureDestination.Trim(),
                    App.GetLiveSources(pluginManager), CancellationToken.None);
            }
            catch (Exception ex)
            {
                vm.StatusText = DiagnosticSecretMasker.Sanitize(PresentationExceptionText.Describe(ex));
            }

            return;
        }

        if (dialogVm.SourceMode == AddToListSourceMode.TitleOnly)
        {
            try
            {
                vm.AddTitleOnlyMedia(dialogVm.MediaName, targetParentId);
            }
            catch (Exception ex)
            {
                vm.StatusText = PresentationExceptionText.Describe(ex);
            }

            return;
        }

        await AddCatalogSourceAsync(vm, dialogVm, generation, targetParentId, CanAddToTarget);
    }

    private async Task AddCatalogSourceAsync(MainWindowViewModel vm, AddToListDialogViewModel source,
        int generation, string? parentId, Func<bool> canAddToTarget)
    {
        if (source.IsSourceInternet &&
            (source.SelectedInternetSource is null || source.AcceptedLiveInternetSettings is null))
        {
            return;
        }

        var sourceKind = source.SourceMode switch
        {
            AddToListSourceMode.Media => AddingProgressSourceKind.Media,
            AddToListSourceMode.Folder => AddingProgressSourceKind.Folder,
            AddToListSourceMode.Internet => AddingProgressSourceKind.Internet,
            _ => throw new ArgumentOutOfRangeException(nameof(source.SourceMode))
        };
        var options = LoadAppOptions();
        var drivePath = source.SelectedDrive?.RootDirectory ?? source.SelectedDrive?.Name ?? string.Empty;
        var progress = new AddingProgressDialogViewModel(TimeProvider.System, logger: logger)
        {
            CanCancel = true,
            SourceKind = sourceKind
        };
        var dialog = new AddingProgressWindow { DataContext = progress };
        var pipeline = new CatalogAddPipeline(vm, progress, canAddToTarget);

        TrackAddingDialog(progress);
        bool completed;
        try
        {
            dialog.Show(this);
            completed = await pipeline.RunAsync(token => sourceKind switch
            {
                AddingProgressSourceKind.Media => ScanMediaAsync(pipeline, source, options, drivePath, parentId, token),
                AddingProgressSourceKind.Folder => ScanFolderAsync(pipeline, source, options, parentId, token),
                _ => pipeline.PublishLiveSourceAsync(cancellationToken =>
                {
                    var internet = source.SelectedInternetSource!;
                    return ServiceProvider.Resolve<CatalogServiceHost>().CreateSourceFolderAsync(internet.LiveSource,
                        generation, parentId, source.MediaName.Trim(), internet.FolderType,
                        source.AcceptedLiveInternetSettings!, physicalRoot: null, App.GetLiveSources(pluginManager),
                        cancellationToken);
                }, token)
            });
        }
        finally
        {
            FinishAddingDialog(progress, dialog);
        }

        if (completed && !source.IsSourceInternet)
        {
            ApplyScanCompletionEffects(options, source.IsSourceMedia ? drivePath : null);
        }

        if (options.ShowScanErrorsAfterScan && pipeline.ScanIssues.Count > 0)
        {
            await new ScanIssuesWindow(pipeline.ScanIssues).ShowDialog(this);
        }
    }

    private Task ScanMediaAsync(CatalogAddPipeline pipeline, AddToListDialogViewModel source,
        AppOptionsDocument options, string drivePath, string? parentId, CancellationToken token)
    {
        var traversal = BuildScanTraversalOptions(options, ScanSourceClassifier.FromDrive(source.SelectedDrive));
        var scanOptions = new MediaScanOptions(
            DrivePathOrName: drivePath,
            MediaName: string.IsNullOrWhiteSpace(source.MediaName) ? source.SelectedDrive?.DisplayName : source.MediaName,
            TargetParentId: parentId,
            RootType: CatalogDocumentType.Media,
            IncludeMediaInfo: source.IncludeMediaInfo,
            IncludeExtendedInfo: options.IncludeMetadata,
            Traversal: traversal);
        var scanner = new MediaCatalogScanner(mediaDriveProvider,
            mediaTargets: ServiceProvider.Resolve<IMediaRootMetadataProvider>(),
            media: ServiceProvider.Resolve<MediaExtensionManager>());
        return pipeline.ScanAndImportAsync((progress, cancellation) => scanner.ScanDetailed(scanOptions, progress, cancellation),
            traversal, options, token);
    }

    private Task ScanFolderAsync(CatalogAddPipeline pipeline, AddToListDialogViewModel source,
        AppOptionsDocument options, string? parentId, CancellationToken token)
    {
        var traversal = BuildScanTraversalOptions(options, ScanSourceClassifier.FromPath(source.SourceValue));
        var scanOptions = new FolderScanOptions(
            FolderPath: source.SourceValue,
            MediaName: string.IsNullOrWhiteSpace(source.MediaName) ? null : source.MediaName,
            TargetParentId: parentId,
            RootType: source.TargetPlacement == AddToListTargetPlacement.NewMedia
                ? CatalogDocumentType.Media
                : CatalogDocumentType.Folder,
            IncludeExtendedInfo: options.IncludeMetadata,
            Traversal: traversal);
        var scanner = new FolderCatalogScanner(
            mediaTargets: ServiceProvider.Resolve<IMediaRootMetadataProvider>(),
            media: ServiceProvider.Resolve<MediaExtensionManager>());
        return pipeline.ScanAndImportAsync((progress, cancellation) => scanner.ScanDetailed(scanOptions, progress, cancellation),
            traversal, options, token);
    }

    private ScanTraversalOptions BuildScanTraversalOptions(AppOptionsDocument options, ScanSourceProfile sourceProfile) =>
        ScanSettingsApplicator.BuildTraversalOptions(options, scanExclusionRuleRepository.GetOrdered(), sourceProfile);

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
}

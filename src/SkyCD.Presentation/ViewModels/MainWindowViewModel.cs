using SkyCD.Plugin.Runtime.Security;
using SkyCD.UI.Localization;
using SkyCD.UI.Capture;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Couchbase.Lite;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Localization;
using SkyCD.Couchbase;
using SkyCD.Couchbase.Attributes;
using SkyCD.Couchbase.Repository;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Documents.Enum;
using SkyCD.UI.Controls.Lists;
using SkyCD.UI.Controls.Preview;
using SkyCD.Plugin.Host.Indexing;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Host.Menu;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.Operations;
using SkyCD.Presentation.Plugins;
using SkyCD.Presentation.Search;
using SkyCD.Presentation.Staging;
using SkyCD.Presentation.UndoRedo;
using SkyCD.Core.UndoRedo;
using SkyCD.Presentation.Tags;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Presentation.Locations;
using SkyCD.Presentation.Collections;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Presentation.Scanning;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private BackgroundMediaSyncService? backgroundMediaSync;

    [ObservableProperty]
    private bool isBackgroundMediaSyncEnabled;

    partial void OnIsBackgroundMediaSyncEnabledChanged(bool value)
    {
        backgroundMediaSync?.Dispose();
        backgroundMediaSync = null;
        if (value && catalogRepository is not null && !isDisposed)
        {
            backgroundMediaSync = new BackgroundMediaSyncService(catalogRepository,
                async (documents, token, canPublish) =>
                {
                    var published = await PublishWithMetadataAsync(documents, enriched =>
                    {
                        var result = new CatalogScanPublisher().PublishDirect(enriched, catalogRepository,
                            new ScanPublishOptions { CancellationToken = token }, undoManager?.History);
                        MarkCatalogEdited(result.IsUndoRecorded);
                        UpdateUndoRedoState();
                        RefreshTreeNodes();
                        RefreshBrowserItemsForSelection();
                        return true;
                    }, null, token, canPublish: canPublish);
                    if (published) InvalidatePreviewImageCache();
                }, () => !isDisposed && !IsProgressVisible, mediaTargets: mediaTargetProvider,
                traversalFactory: scanTraversalFactory);
            backgroundMediaSync.Failed += message => ReportPersistentStatus($"Background media sync failed: {message}");
            backgroundMediaSync.Start();
        }
        RebuildMenuItems();
    }

    [RelayCommand]
    private void ToggleBackgroundMediaSync() => IsBackgroundMediaSyncEnabled = !IsBackgroundMediaSyncEnabled;
    private readonly IDisposable localizationSubscription;
    private bool isDisposed;
    private bool previewArtifactReclaimPending;

    private readonly CatalogDocumentRepository? catalogRepository;
    private OpenCatalogState? openCatalogState;
    private CatalogFeatureExtensionManager? catalogFeatures;
    private readonly CatalogUndoManager? undoManager;
    private readonly CatalogTagService? tagService;
    private readonly TagDocumentRepository? tagRepository;
    private readonly CatalogLocationService? locationService;
    private readonly LocationDocumentRepository? locationRepository;
    private readonly VirtualCollectionService? collectionService;
    private readonly VirtualCollectionDocumentRepository? collectionRepository;
    private readonly Func<ScanTraversalOptions>? scanTraversalFactory;
    private readonly Func<AiScanPolicy>? aiScanPolicyFactory;
    private readonly bool shouldSeedDefaultCatalog;
    private readonly List<CatalogDocument>? inMemoryCatalogEntries;
    private readonly IStringLocalizer propertyValueLocalizer;
    private Dictionary<string, BrowserTreeNode> treeNodesByKey;
    private BrowserTreeNode? renamingNode;
    private readonly Dictionary<string, string> commentsByObjectKey = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, List<CatalogDocument>> addedItemsByNodeKey =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, HashSet<string>> deletedItemNamesByNodeKey =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, Dictionary<string, string>> renamedBrowserItemNamesByNodeKey =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly List<string> statusTransitions = [];
    private readonly List<int> progressTransitions = [];
    private readonly List<StatusVariantDocument> statusVariants = [];
    private readonly IMediaCacheStore mediaCacheStore;
    private readonly bool ownsMediaCacheStore;
    private readonly MediaPreviewImageService mediaPreviewImages;
    private readonly MediaPreviewResolver mediaPreviewResolver;
    private readonly MediaCacheThumbnailProvider browserThumbnailProvider;
    private readonly MediaCacheSearchFieldProvider searchFieldProvider;
    private IReadOnlyList<MainMenuItemViewModel> topMenuItems = [];

    // Cached rather than computed on each get: an open ContextMenu binds ItemsSource to these, and
    // handing it a new list tears down its items mid-click. State changes go through
    // RefreshTopMenuState, which mutates the cached items in place. The lists notify collection
    // changes so a rebound context menu picks up contributions added or removed with a plugin.
    private readonly ObservableCollection<MainMenuItemViewModel> browserContextMenuItems = [];
    private readonly ObservableCollection<MainMenuItemViewModel> treeContextMenuItems = [];
    private List<DetailsColumnSettingDocument> detailsColumnSettings = DetailsColumnsCatalog.CreateDefaultSettings();
    private IReadOnlyList<MainMenuItemViewModel> detailsHeaderMenuItems = [];
    private static string DefaultStatusText => LocalizationService.Current.Get(TextKeys.Done);
    private const string ItemStatusNamePropertyKey = "StatusName";
    private const string ItemStatusIconGlyphPropertyKey = "StatusIconGlyph";
    private const string ItemStatusIconColorPropertyKey = "StatusIconColor";
    private const string ItemStatusIconTextPropertyKey = "StatusIconText";

    /// <summary>Record deletions between progress reports, so a large subtree keeps the bar moving.</summary>
    private const int ProgressReportInterval = 100;

    public event EventHandler? AddToListRequested;
    public event EventHandler? NewCatalogRequested;
    public event EventHandler? OpenCatalogRequested;
    public event EventHandler? SaveCatalogAsRequested;
    public event EventHandler? SaveCatalogRequested;
    public event EventHandler? ExportCatalogRequested;
    public event EventHandler? AboutRequested;
    public event EventHandler? FindCatalogRequested;
    public event EventHandler<AdvancedFindDialogRequestedEventArgs>? AdvancedFindRequested;
    public event EventHandler<OptionsDialogRequestedEventArgs>? OptionsRequested;
    public event EventHandler? DetailsColumnsChanged;
    public event EventHandler<PropertiesDialogRequestedEventArgs>? PropertiesRequested;
    public event EventHandler<TagsDialogRequestedEventArgs>? TagsRequested;
    public event EventHandler? ExitRequested;
    public event EventHandler? FocusBrowserRequested;
    public event EventHandler? FocusTreeRequested;
    public event EventHandler? RenameRequested;

    private MenuExtensionManager menuExtensionManager;
    private DescriptionExtensionManager descriptionExtensionManager = new([]);
    private IOnlineMetadataService? onlineMetadataService;
    private AiDescriptionService? aiDescriptionService;
    private CatalogMetadataWorkflow? catalogMetadataWorkflow;
    private CancellationTokenSource? pluginCommandCancellation;
    private MediaMetadataService? mediaMetadataService;
    private IMediaTargetMetadataProvider? mediaTargetProvider;
    private AudioCdMetadataService? audioCdMetadataService;
    private readonly SemaphoreSlim metadataPublicationGate = new(1, 1);
    private readonly CancellationTokenSource metadataLifetime = new();

    // Captured files are enqueued durably and extracted off the UI thread; the queue lives in the catalog
    // database so a restart resumes whatever a capture wrote but nothing extracted yet.
    private const int MaxCaptureMetadataAttempts = 3;
    private CaptureMetadataQueueRepository? captureMetadataQueue;
    private CancellationTokenSource? captureQueueLifetime;
    private readonly object captureQueueGate = new();
    private Task? captureQueueTask;

    // Ancestor counts after a deletion run off the UI thread; cancelling this stops them when the view
    // model closes so a recount cannot write into a repository the catalog owner has already released.
    private readonly CancellationTokenSource sizeMaintenanceLifetime = new();

    private readonly ICpuLoadSampler cpuLoadSampler = new SystemCpuLoadSampler();
    private readonly object viewRefreshLock = new();
    private Func<string, string, Task<bool>>? deleteConfirmation;

    public void RefreshMediaServices(MediaExtensionManager updatedManager,
        IMediaTargetMetadataProvider? mediaTargets = null, IndexWorkItemSequence? indexWorkItems = null)
    {
        ArgumentNullException.ThrowIfNull(updatedManager);
        mediaMetadataService = new MediaMetadataService(updatedManager, mediaCacheStore, workItems: indexWorkItems);
        RequestCaptureMetadataExtraction();
        mediaTargetProvider = mediaTargets;
        InvalidateMediaCatalogEffects();
        audioCdMetadataService = mediaTargets is null
            ? null
            : new AudioCdMetadataService(mediaTargets, mediaCacheStore);
        if (backgroundMediaSync is not null)
        {
            OnIsBackgroundMediaSyncEnabledChanged(IsBackgroundMediaSyncEnabled);
        }
    }

    private static bool HasLocalSource(CatalogDocument entry, IReadOnlyDictionary<string, CatalogDocument> catalog)
    {
        if (entry.Type != CatalogDocumentType.File ||
            !entry.Properties.TryGetValue(MediaMetadataService.SourcePathPropertyKey, out var path) ||
            string.IsNullOrWhiteSpace(path?.ToString()))
        {
            return false;
        }

        var visited = new HashSet<string>(StringComparer.Ordinal) { entry.Id };
        var parentId = entry.ParentId;
        while (!string.IsNullOrWhiteSpace(parentId) && visited.Add(parentId) && catalog.TryGetValue(parentId, out var parent))
        {
            if (parent.Type == CatalogDocumentType.NetworkFolder) return false;
            parentId = parent.ParentId;
        }

        return true;
    }

    public void RefreshPluginMenuServices(MenuExtensionManager updatedManager)
    {
        menuExtensionManager = updatedManager ?? throw new ArgumentNullException(nameof(updatedManager));
        RebuildMenuItems();
        OnPropertyChanged(nameof(TopMenuItems));
        OnPropertyChanged(nameof(FileMenuItems));
        OnPropertyChanged(nameof(EditMenuItems));
        OnPropertyChanged(nameof(ViewMenuItems));
        OnPropertyChanged(nameof(ToolsMenuItems));
        OnPropertyChanged(nameof(HelpMenuItems));
        OnPropertyChanged(nameof(BrowserContextMenuItems));
        OnPropertyChanged(nameof(TreeContextMenuItems));
    }

    /// <summary>
    /// Rebinds the AI description capability after plugins are discovered or reloaded. Descriptions that
    /// were already captured stay readable both with and without a provider.
    /// </summary>
    public void RefreshDescriptionServices(DescriptionExtensionManager updatedManager,
        IOnlineMetadataService? onlineMetadata = null)
    {
        descriptionExtensionManager = updatedManager ?? throw new ArgumentNullException(nameof(updatedManager));
        onlineMetadataService = onlineMetadata;
        RebuildDescriptionService();
        RebuildMenuItems();
        OnPropertyChanged(nameof(ToolsMenuItems));
        RefreshTopMenuState();
    }

    private void RebuildDescriptionService()
    {
        aiDescriptionService = catalogRepository is null
            ? null
            : new AiDescriptionService(catalogRepository, mediaCacheStore, descriptionExtensionManager.Capability,
                aiScanPolicyFactory);
        catalogMetadataWorkflow = catalogRepository is not null && onlineMetadataService is not null
            ? new CatalogMetadataWorkflow(catalogRepository, mediaCacheStore, onlineMetadataService)
            : null;
    }

    private void RebuildMenuItems()
    {
        topMenuItems = BuildTopMenuItems();
        ReplaceMenuItems(browserContextMenuItems, BuildBrowserContextMenuItems());
        ReplaceMenuItems(treeContextMenuItems, BuildTreeContextMenuItems());
        RefreshDetailsHeaderMenuItems();
    }

    private static void ReplaceMenuItems(
        ObservableCollection<MainMenuItemViewModel> target,
        IReadOnlyList<MainMenuItemViewModel> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }

    private void RefreshDetailsHeaderMenuItems()
    {
        if (detailsHeaderMenuItems.Count == 0)
        {
            var items = new List<MainMenuItemViewModel>(DetailsColumnsCatalog.All.Count + 2);
            foreach (var definition in DetailsColumnsCatalog.All)
            {
                items.Add(new MainMenuItemViewModel
                {
                    Key = "details_column_" + definition.Id,
                    Command = ToggleDetailsColumnCommand,
                    CommandParameter = definition.Id,
                    ToggleType = MenuItemToggleType.CheckBox
                });
            }

            items.Add(Separator());
            items.Add(new MainMenuItemViewModel
            {
                Key = "details_columns_options",
                Command = OpenDetailsColumnsOptionsCommand
            });
            detailsHeaderMenuItems = items;
        }

        var visibility = detailsColumnSettings.ToDictionary(
            static setting => setting.Id,
            static setting => setting.IsVisible,
            StringComparer.OrdinalIgnoreCase);

        foreach (var item in detailsHeaderMenuItems)
        {
            if (item.Key == "details_columns_options")
            {
                item.Header = LocalizationService.Current.Get(UiKeys.ConfigureColumns);
                continue;
            }

            var definition = DetailsColumnsCatalog.Find(item.CommandParameter as string);
            if (definition is null)
            {
                continue;
            }

            item.Header = definition.IsRequired
                ? LocalizationService.Current.Format(UiKeys.DetailsColumnRequiredHeader, definition.Header)
                : definition.Header;
            item.IsEnabled = !definition.IsRequired;
            item.IsChecked = visibility.TryGetValue(definition.Id, out var isVisible) && isVisible;
        }
    }

    private MainWindowViewModel(
        IRepository<CatalogDocument> catalogRepository,
        IStringLocalizer propertyValueLocalizer,
        MenuExtensionManager menuExtensionManager,
        bool shouldSeedDefaultCatalog,
        CatalogUndoManager? undoManager = null)
    {
        this.catalogRepository = catalogRepository as CatalogDocumentRepository
                                 ?? throw new InvalidOperationException(
                                     "Catalog repository must be CatalogDocumentRepository.");
        this.undoManager = undoManager;
        this.tagRepository = CreateTagDocuments(this.catalogRepository);
        this.tagService = this.tagRepository is not null
            ? new CatalogTagService(this.catalogRepository, this.tagRepository)
            : null;
        this.locationRepository = CreateLocationDocuments(this.catalogRepository);
        this.locationService = this.locationRepository is not null
            ? new CatalogLocationService(this.catalogRepository, this.locationRepository)
            : null;
        this.collectionRepository = CreateCollectionDocuments(this.catalogRepository);
        this.captureMetadataQueue = OpenSiblingRepository<CaptureMetadataQueueDocument,
            CaptureMetadataQueueRepository>(this.catalogRepository);
        this.scanTraversalFactory = CreateScanTraversalFactory(this.catalogRepository);
        this.aiScanPolicyFactory = CreateAiScanPolicyFactory(this.catalogRepository);
        this.propertyValueLocalizer =
            propertyValueLocalizer ?? throw new ArgumentNullException(nameof(propertyValueLocalizer));
        this.menuExtensionManager = menuExtensionManager ?? throw new ArgumentNullException(nameof(menuExtensionManager));
        this.shouldSeedDefaultCatalog = shouldSeedDefaultCatalog;

        mediaCacheStore = MediaCacheStore.Create(this.catalogRepository.Collection?.Database);
        ownsMediaCacheStore = true;
        mediaPreviewResolver = new MediaPreviewResolver(mediaCacheStore);
        mediaPreviewImages = new MediaPreviewImageService(mediaPreviewResolver);
        browserThumbnailProvider = new MediaCacheThumbnailProvider(mediaPreviewResolver, mediaPreviewImages);
        searchFieldProvider = new MediaCacheSearchFieldProvider(mediaCacheStore);
        this.collectionService = this.collectionRepository is not null
            ? new VirtualCollectionService(this.catalogRepository, this.collectionRepository,
                () => BuildAdvancedFindMetadata().Lookup, entries => ProjectLocations(entries), BuildContributedSearchFields, searchFieldProvider)
            : null;

        EnsureSeedData();
        treeNodes.Clear();
        foreach (var node in GetTreeNodes()) treeNodes.Add(node);

        var allTreeNodes = FlattenNodes(TreeNodes).ToArray();
        treeNodesByKey = allTreeNodes.ToDictionary(static node => node.Key, StringComparer.Ordinal);
        RebuildMenuItems();
        SelectedTreeNode = TreeNodes.FirstOrDefault();
        RefreshBrowserItemsForSelection();
        RefreshTopMenuState();
        localizationSubscription = LocalizationObserver.Observe(this, static vm => vm.RefreshLocalization());
        AttachHistoryNotifications();
        RebuildDescriptionService();

        try
        {
            if (this.catalogRepository?.Collection?.Database is { } db)
            {
                using var store = new CouchbaseScanStagingStore(db);
                store.CleanupAbandonedSessions(TimeSpan.FromHours(24));
            }
        }
        catch
        {
            // Best effort cleanup of abandoned staging sessions on startup
        }
    }

    /// <summary>
    /// Connects the host-owned open-catalog state that the plugin catalog and storage APIs project from.
    /// </summary>
    public void AttachOpenCatalogState(OpenCatalogState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        openCatalogState = state;
        state.Attach(catalogRepository);
        state.Path = CurrentCatalogPath;
    }

    /// <summary>
    /// Queues captured entries durably and drains the queue in the background, so a capture keeps importing
    /// while metadata extraction runs off the UI thread and resumes after a restart.
    /// </summary>
    private void EnqueueCapturedEntries(IReadOnlyList<string> entryIds)
    {
        var queue = captureMetadataQueue;
        if (queue is null || entryIds.Count == 0 || isDisposed)
        {
            return;
        }

        var enqueuedAt = DateTimeOffset.UtcNow;
        foreach (var entryId in entryIds)
        {
            queue.Enqueue(entryId, enqueuedAt);
        }

        RequestCaptureMetadataExtraction();
    }

    private void RequestCaptureMetadataExtraction()
    {
        CancellationToken token;
        lock (captureQueueGate)
        {
            if (captureQueueTask is { IsCompleted: false })
            {
                return;
            }

            captureQueueLifetime?.Dispose();
            captureQueueLifetime = new CancellationTokenSource();
            token = captureQueueLifetime.Token;
            captureQueueTask = Task.Run(() => DrainCaptureMetadataQueueAsync(token), token);
        }
    }

    private async Task DrainCaptureMetadataQueueAsync(CancellationToken cancellationToken)
    {
        var extractedAny = false;
        try
        {
            while (!cancellationToken.IsCancellationRequested && !isDisposed)
            {
                var queue = captureMetadataQueue;
                var repository = catalogRepository;
                var service = mediaMetadataService;
                if (queue is null || repository is null)
                {
                    return;
                }

                var pending = queue.GetPending();
                if (pending.Count == 0)
                {
                    if (extractedAny)
                    {
                        ReportPersistentStatus(
                            LocalizationService.Current.Get(TextKeys.CaptureMetadataExtracted));
                    }

                    return;
                }

                // A queue with no capable extractor stays pending until services are refreshed; dropping it
                // would lose the work a capture already imported.
                if (service is null || !service.CanCollect)
                {
                    return;
                }
                ReportPersistentStatus(
                    LocalizationService.Current.Format(TextKeys.CaptureMetadataExtracting, pending.Count));

                var catalog = repository.GetAll();
                var extracted = 0;
                var retried = 0;
                foreach (var item in pending)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var entry = catalog.FirstOrDefault(candidate => candidate.Id == item.EntryId);
                    if (entry is null)
                    {
                        queue.Remove(item.EntryId);
                        continue;
                    }

                    MediaMetadataOutcome outcome;
                    try
                    {
                        outcome = await service.CollectAsync(entry, catalog, cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception exception)
                    {
                        Debug.WriteLine($"Captured entry metadata extraction failed: {exception.Message}");
                        queue.Remove(item.EntryId);
                        continue;
                    }

                    if (outcome.SkipReason == MediaMetadataSkipReason.SourceUnavailable &&
                        item.Attempts + 1 < MaxCaptureMetadataAttempts)
                    {
                        queue.RecordAttempt(item.EntryId);
                        retried++;
                        continue;
                    }

                    queue.Remove(item.EntryId);
                    extracted++;
                }

                if (extracted > 0)
                {
                    extractedAny = true;
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (!isDisposed)
                        {
                            RefreshBrowserItemsForSelection(preserveViewport: true);
                        }
                    });
                }

                if (retried > 0 && extracted == 0)
                {
                    // The sources may still be flushing; back off before the next attempt.
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            // The queue is durable, so a failed pass loses nothing; the next request resumes it.
            Debug.WriteLine($"Captured entry metadata queue stopped: {exception.Message}");
        }
    }

    private void ReportPersistentStatus(string status)
    {
        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            if (!isDisposed)
            {
                StatusText = status;
            }

            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!isDisposed)
            {
                StatusText = status;
            }
        });
    }

    private void StopCaptureMetadataQueue()
    {
        lock (captureQueueGate)
        {
            captureQueueLifetime?.Cancel();
            captureQueueLifetime = null;
            captureQueueTask = null;
        }
    }

    /// <summary>Gets whether captured files can be written into an open, writable catalog right now.</summary>
    public bool IsCaptureCatalogOpen => !isDisposed && !IsCatalogLoading && catalogRepository is not null;
    private const string CaptureConfigurationPrefix = "Source factory: ";
    private const string CaptureLocalizationValuePrefix = "i18n:";
    private const string CapturePausedProperty = "CapturePaused";
    private static bool IsCaptureFolder(CatalogDocument document) =>
        document.Type == CatalogDocumentType.Folder &&
        (document.IconGlyph == CatalogDocument.CaptureFolderIconGlyph ||
         document.Properties.ContainsKey(ICaptureCatalogPlacement.SourceIdProperty));

    internal static bool IsPausedCaptureFolder(CatalogDocument document) =>
        document.Properties.TryGetValue(CapturePausedProperty, out var value) &&
        bool.TryParse(value?.ToString(), out var paused) && paused;

    public bool IsCapturePaused(string sourceId, string folder, string? parentId)
    {
        var repository = catalogRepository;
        if (repository is null || !IsCaptureCatalogOpen)
        {
            return false;
        }

        var parent = parentId is not null && repository.Get(parentId) is { } selected && DropDestination.IsContainer(selected.Type)
            ? parentId
            : repository.GetRoots().FirstOrDefault(entry => DropDestination.IsContainer(entry.Type))?.Id;
        return parent is not null &&
            FindCaptureFolder(repository, parent, folder, sourceId) is { } captureFolder &&
            IsPausedCaptureFolder(captureFolder);
    }

    [RelayCommand]
    private void ToggleCapturePaused(string? folderId)
    {
        if (catalogRepository is not { } repository || folderId is null || !IsCaptureCatalogOpen)
        {
            return;
        }

        var liveSourceChanged = false;
        DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            if (repository.Get(folderId) is not { } folder || !IsCaptureFolder(folder))
            {
                return;
            }

            folder.Properties[CapturePausedProperty] = !IsPausedCaptureFolder(folder);
            repository.Save(folder.Id, folder);
            liveSourceChanged = folder.Properties.ContainsKey(CatalogRecordProjection.SourceTypeProperty);
            MarkCatalogEdited(isUndoRecorded: false);
        });
        if (liveSourceChanged)
        {
            openCatalogState?.NotifyLiveSourceFoldersChanged();
        }

        RefreshFeatureContextMenus();
    }

    private IEnumerable<MainMenuItemViewModel> BuildCapturePauseMenu(string? folderId)
    {
        if (folderId is not null && FindCatalogDocument(folderId) is { } folder && IsCaptureFolder(folder))
        {
            yield return Separator();
            yield return new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(UiKeys.CapturePause),
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = IsPausedCaptureFolder(folder),
                Command = ToggleCapturePausedCommand,
                CommandParameter = folder.Id
            };
            if (HasLiveSourceDestination(folder))
            {
                yield return new MainMenuItemViewModel
                {
                    Header = LocalizationService.Current.Get(UiKeys.LiveSourceDestination),
                    Command = ChangeLiveSourceDestinationCommand,
                    CommandParameter = folder.Id
                };
            }
        }
    }

    public async Task EnsureCaptureFolderAsync(string name, string? parentId, string? sourceId = null,
        IReadOnlyDictionary<string, string>? configuration = null)
    {
        var repository = catalogRepository;
        if (repository is null || !IsCaptureCatalogOpen)
        {
            throw new MotionCaptureCatalogUnavailableException();
        }

        var changedFolders = new List<string>();
        var configurationChanged = false;
        await Task.Run(() => DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            if (!ReferenceEquals(catalogRepository, repository) || !IsCaptureCatalogOpen)
            {
                throw new MotionCaptureCatalogUnavailableException();
            }

            var parent = ResolveCaptureParent(repository, parentId);
            var folderId = EnsureCaptureFolder(repository, parent, name, isCaptureSource: true,
                changedFolders: changedFolders, sourceId: sourceId);
            if (configuration is not null && repository.Get(folderId) is { } folder)
            {
                const string prefix = CaptureConfigurationPrefix;
                foreach (var key in folder.Properties.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal) &&
                             !configuration.ContainsKey(key[prefix.Length..])).ToArray())
                {
                    folder.Properties.Remove(key);
                    configurationChanged = true;
                }
                foreach (var (label, value) in configuration)
                {
                    var key = prefix + label;
                    if (!folder.Properties.TryGetValue(key, out var existing) || !Equals(existing, value))
                    {
                        folder.Properties[key] = value;
                        configurationChanged = true;
                    }
                }
                if (configurationChanged)
                {
                    repository.Save(folderId, folder);
                }
            }
        }));

        void Refresh()
        {
            if (!isDisposed && ReferenceEquals(catalogRepository, repository) &&
                (changedFolders.Count > 0 || configurationChanged))
            {
                RefreshTreeNodes();
                RefreshBrowserItemsForSelection();
                MarkCatalogEdited(isUndoRecorded: false);
            }
        }

        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            Refresh();
        }
        else
        {
            await Dispatcher.UIThread.InvokeAsync(Refresh);
        }
    }

    private static string ResolveCaptureParent(CatalogDocumentRepository repository, string? parentId)
    {
        if (parentId is not null && repository.Get(parentId) is { } parent && DropDestination.IsContainer(parent.Type))
        {
            return parentId;
        }

        var root = repository.GetRoots().FirstOrDefault(entry => DropDestination.IsContainer(entry.Type));
        if (root is not null)
        {
            return root.Id;
        }

        var libraryId = DropDestination.LibraryRootId;
        repository.Save(libraryId, new CatalogDocument
        {
            Id = libraryId,
            Name = "Library",
            Type = CatalogDocumentType.Folder
        });
        return libraryId;
    }

    private static string EnsureCaptureFolder(CatalogDocumentRepository repository, string parent, string name,
        bool isCaptureSource = false, List<string>? changedFolders = null, string? sourceId = null)
    {
        var existing = FindCaptureFolder(repository, parent, name, sourceId);
        if (existing is not null)
        {
            var changed = false;
            if (isCaptureSource && !existing.Properties.ContainsKey("Icon"))
            {
                existing.Properties["Icon"] = CatalogDocument.CaptureFolderIconGlyph;
                changed = true;
            }

            if (sourceId is not null && !existing.Properties.ContainsKey(ICaptureCatalogPlacement.SourceIdProperty))
            {
                existing.Properties[ICaptureCatalogPlacement.SourceIdProperty] = sourceId;
                changed = true;
            }

            if (changed)
            {
                repository.Save(existing.Id, existing);
                changedFolders?.Add(existing.Id);
            }

            return existing.Id;
        }

        var id = Guid.NewGuid().ToString("N");
        var folder = new CatalogDocument
        {
            Id = id,
            ParentId = parent,
            Name = name,
            Type = CatalogDocumentType.Folder
        };
        if (isCaptureSource)
        {
            folder.Properties["Icon"] = CatalogDocument.CaptureFolderIconGlyph;
        }

        if (sourceId is not null)
        {
            folder.Properties[ICaptureCatalogPlacement.SourceIdProperty] = sourceId;
        }

        repository.Save(id, folder);
        changedFolders?.Add(id);
        return id;
    }

    private static CatalogDocument? FindCaptureFolder(CatalogDocumentRepository repository, string parent,
        string name, string? sourceId)
    {
        var children = repository.GetChildrenOf(parent);
        if (sourceId is not null)
        {
            var bySource = children.FirstOrDefault(entry => entry.Type == CatalogDocumentType.Folder &&
                entry.Properties.TryGetValue(ICaptureCatalogPlacement.SourceIdProperty, out var id) &&
                string.Equals(id?.ToString(), sourceId, StringComparison.Ordinal));
            if (bySource is not null)
            {
                return bySource;
            }
        }

        return children.FirstOrDefault(entry => entry.Type == CatalogDocumentType.Folder && entry.Name == name &&
            (sourceId is null || !entry.Properties.ContainsKey(ICaptureCatalogPlacement.SourceIdProperty)));
    }

    /// <summary>
    /// Writes captured files into the open catalog under the capture folder the plugin reports, then queues
    /// their metadata extraction. Safe to call from a plugin worker thread.
    /// </summary>
    public async Task ImportSourceFilesAsync(IReadOnlyList<SourceFile> files,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count <= 0)
        {
            return;
        }

        // The plugin keeps running across catalog switches, so the repository and root are resolved on
        // every call instead of when the capture source was configured.
        var repository = catalogRepository;
        if (repository is null || !IsCaptureCatalogOpen)
        {
            throw new MotionCaptureCatalogUnavailableException();
        }

        var importedParents = new List<string?>();
        var createdEntryIds = new List<string>();
        var changedFolders = new List<string>();
        await Task.Run(() => DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            if (!IsCaptureCatalogOpen)
            {
                throw new MotionCaptureCatalogUnavailableException();
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                file.Properties.TryGetValue(ICaptureCatalogPlacement.ParentIdProperty, out var selectedParent);
                file.Properties.TryGetValue(ICaptureCatalogPlacement.SourceIdProperty, out var captureSourceId);
                var destination = ResolveCaptureParent(repository, selectedParent);
                var folder = EnsureCaptureFolder(repository, destination, file.Folder, isCaptureSource: true,
                    changedFolders: changedFolders, sourceId: captureSourceId);
                var parent = EnsureCaptureFolder(repository, folder, file.Date, changedFolders: changedFolders);
                file.Properties.TryGetValue(ICaptureCatalogPlacement.TemporaryPathProperty, out var temporaryPath);
                var temporary = temporaryPath is not null && string.Equals(Path.GetFileName(temporaryPath), file.Name,
                    StringComparison.Ordinal);
                var id = temporaryPath is null ? Guid.NewGuid().ToString("N") :
                    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                        System.Text.Encoding.UTF8.GetBytes($"{parent}/{temporaryPath}"))[..16]).ToLowerInvariant();
                var properties = new PropertiesCollection();
                foreach (var property in file.Properties)
                {
                    if (!property.Key.Equals(ICaptureCatalogPlacement.ParentIdProperty, StringComparison.OrdinalIgnoreCase) &&
                        !property.Key.Equals(ICaptureCatalogPlacement.SourceIdProperty, StringComparison.OrdinalIgnoreCase) &&
                        !property.Key.Equals(ICaptureCatalogPlacement.TemporaryPathProperty, StringComparison.OrdinalIgnoreCase))
                    {
                        properties[property.Key] = property.Value;
                    }
                }
                repository.Save(id, new CatalogDocument
                {
                    Id = id,
                    ParentId = parent,
                    Name = file.Name,
                    Size = file.Size,
                    Type = CatalogDocumentType.File,
                    Properties = properties
                });
                importedParents.Add(parent);
                if (!temporary)
                {
                    createdEntryIds.Add(id);
                }
            }
        }), cancellationToken).ConfigureAwait(false);

        EnqueueCapturedEntries(createdEntryIds);

        // Captured files land in folders that were just created empty, so their totals have to be
        // summed from the files in the same pass (#1001).
        await Task.Run(
            () => CatalogSizeMaintenance.RecalculateAncestors(repository, importedParents),
            cancellationToken).ConfigureAwait(false);

        void RefreshAfterImport()
        {
            if (isDisposed)
            {
                return;
            }

            if (changedFolders.Count > 0)
            {
                RefreshTreeNodes();
            }

            RefreshBrowserItemsForSelection(preserveViewport: true);
            MarkCatalogEdited(isUndoRecorded: false);
        }

        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            RefreshAfterImport();
        }
        else
        {
            await Dispatcher.UIThread.InvokeAsync(RefreshAfterImport);
        }
    }

    internal async Task RemoveExpiredCaptureAsync(string sourceId, string folder, string? parentId, string path,
        CancellationToken cancellationToken)
    {
        if (catalogRepository is not { } repository || !IsCaptureCatalogOpen)
        {
            return;
        }

        string? changedParent = null;
        await Task.Run(() => DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            if (!ReferenceEquals(catalogRepository, repository) || !IsCaptureCatalogOpen)
            {
                return;
            }

            var root = parentId is not null && repository.Get(parentId) is { } parent && DropDestination.IsContainer(parent.Type)
                ? parentId
                : repository.GetRoots().FirstOrDefault(entry => DropDestination.IsContainer(entry.Type))?.Id;
            if (root is null || FindCaptureFolder(repository, root, folder, sourceId) is not { } sourceFolder ||
                FindCaptureFolder(repository, sourceFolder.Id, Path.GetFileName(Path.GetDirectoryName(path))!, null) is not { } day)
            {
                return;
            }

            foreach (var file in repository.GetChildrenOf(day.Id).Where(entry => entry.Type == CatalogDocumentType.File &&
                         entry.Name == Path.GetFileName(path) && entry.Properties.TryGetValue("FullName", out var stored) &&
                         string.Equals(path, stored?.ToString(), StringComparison.Ordinal)).ToArray())
            {
                using var storedDocument = repository.Collection.GetDocument(file.Id);
                if (storedDocument is not null)
                {
                    repository.Collection.Delete(storedDocument);
                    changedParent = day.Id;
                }
            }
        }), cancellationToken).ConfigureAwait(false);

        if (changedParent is null)
        {
            return;
        }

        // The direct collection delete bypasses the repository's snapshot invalidation.
        repository.InvalidateSnapshot();
        await Task.Run(() => CatalogSizeMaintenance.RecalculateAncestors(repository, [changedParent]),
            cancellationToken).ConfigureAwait(false);

        void Refresh()
        {
            if (!isDisposed && ReferenceEquals(catalogRepository, repository))
            {
                RefreshBrowserItemsForSelection(preserveViewport: true);
                MarkCatalogEdited(isUndoRecorded: false);
            }
        }

        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            Refresh();
        }
        else
        {
            await Dispatcher.UIThread.InvokeAsync(Refresh);
        }
    }

    /// <summary>Reports a capture-plugin message on the status bar from any thread.</summary>
    public Task ReportCaptureMessageAsync(string message, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(message))
        {
            return Task.CompletedTask;
        }

        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            if (!isDisposed)
            {
                StatusText = message;
            }

            return Task.CompletedTask;
        }

        return Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (!isDisposed)
            {
                StatusText = message;
            }
        }).GetTask();
    }

    /// <summary>
    /// Connects the enabled feature plugins whose decorations, columns and commands the host renders.
    /// </summary>
    public void RefreshCatalogFeatureServices(CatalogFeatureExtensionManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);
        if (catalogFeatures is not null)
        {
            catalogFeatures.DataChanged -= OnCatalogFeatureDataChanged;
            catalogFeatures.DetailsTabRequested -= OnCatalogFeatureDetailsTabRequested;
        }

        catalogFeatures = manager;
        manager.DataChanged += OnCatalogFeatureDataChanged;
        manager.DetailsTabRequested += OnCatalogFeatureDetailsTabRequested;
        RefreshToolbarMenu();
        RefreshTopMenuState();
        RaiseToolbarItemsChanged();
        DetailsColumnsCatalog.SetContributedColumns(manager.GetDetailsColumns().Select(contribution =>
            new DetailsColumnDefinition
            {
                Id = contribution.Key,
                HeaderKey = contribution.Title,
                ValuePath = "Plugin:" + contribution.Key,
                Width = new Avalonia.Controls.GridLength(140, Avalonia.Controls.GridUnitType.Pixel),
                ValueSelector = item => item is CatalogDocument document
                    ? contribution.SelectValue(ToCatalogEntry(document))
                    : null
            }));
        OnPropertyChanged(nameof(BrowserDetailsColumns));
        RefreshFeatureContextMenus();
        RefreshTreeNodes();
        RefreshBrowserItemsForSelection();
    }

    private static CatalogEntry ToCatalogEntry(CatalogDocument document) =>
        new(
            document.Id,
            document.Name,
            "/" + document.Name,
            document.ParentId,
            document.Type switch
            {
                CatalogDocumentType.Folder or CatalogDocumentType.NetworkFolder => CatalogEntryKind.Folder,
                CatalogDocumentType.File => CatalogEntryKind.File,
                CatalogDocumentType.Media => CatalogEntryKind.Media,
                _ => CatalogEntryKind.Other
            },
            document.Size,
            document.Properties.ToDictionary(
                static property => property.Key,
                static property => property.Value?.ToString() ?? string.Empty,
                StringComparer.Ordinal));

    private void OnCatalogFeatureDataChanged(object? sender, EventArgs e)
    {
        // Feature plugins raise this from their own threads (dialog close, import worker); the catalog
        // collections are bound to the UI and can only be refreshed there.
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnCatalogFeatureDataChanged(sender, e));
            return;
        }

        if (isDisposed)
        {
            return;
        }

        if (IsCatalogLoading)
        {
            // The open handler replaces this catalog and view model when the load completes, so rebuilding
            // the outgoing tree here would only block the dispatcher while the window loads (#1109).
            return;
        }

        RefreshTreeNodes();
        RefreshBrowserItemsForSelection();
        RefreshTopMenuState();
    }

    private void OnCatalogFeatureDetailsTabRequested(object? sender, EntryDetailsTabRequestEventArgs e)
    {
        // Entry and menu commands run synchronously on the UI thread, so the dialog can open directly.
        if (isDisposed)
        {
            return;
        }

        ShowProperties(e.TabKey);
    }

    private IReadOnlyList<CatalogDocument> ApplyCatalogDecorations(IReadOnlyList<CatalogDocument> entries)
    {
        foreach (var entry in entries)
        {
            entry.Properties.TryGetValue(InternetSourceRefreshSettings.ErrorKey, out var error);
            entry.SetDecoration(error is string ? "!" : null, null, error as string, attention: error is string);
        }

        if (catalogFeatures is null || entries.Count == 0)
        {
            return entries;
        }

        var byId = entries
            .GroupBy(static entry => entry.Id, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.Ordinal);
        var projected = entries.Select(entry => CatalogEntryProjection.Project(entry, byId)).ToArray();
        foreach (var decoration in catalogFeatures.GetDecorations(projected))
        {
            if (byId.TryGetValue(decoration.EntryId, out var document))
            {
                document.SetDecoration(decoration.BadgeText, decoration.BadgeIcon, decoration.Tooltip,
                    decoration.Attention);
            }
        }

        return entries;
    }

    public MainWindowViewModel(
        RepositoryManager repositoryManager)
        : this(
            repositoryManager.For<CatalogDocument>(),
            new PropertyValueLocalizer(),
            CreateEmptyMenuExtensionManager(),
            RegisterAppStart(repositoryManager),
            new CatalogUndoManager((CatalogDocumentRepository)repositoryManager.For<CatalogDocument>()))
    {
    }

    /// <summary>
    /// Opens the tag repository on the catalog database without changing the
    /// view-model constructor surface: persistence tests construct this type
    /// through a fixed-arity private constructor, so new services must be wired
    /// internally rather than as extra parameters.
    /// </summary>
    private static TagDocumentRepository? CreateTagDocuments(CatalogDocumentRepository catalog)
    {
        try
        {
            var database = catalog.Collection?.Database;
            if (database is null)
            {
                return null;
            }

            var mapping = (CouchbaseDocument?)typeof(TagDocument)
                .GetCustomAttributes(typeof(CouchbaseDocument), inherit: false)
                .FirstOrDefault();
            if (mapping is null || string.IsNullOrWhiteSpace(mapping.CollectionName))
            {
                return null;
            }

            var collection = database.GetCollection(mapping.CollectionName, global::Couchbase.Lite.Collection.DefaultScopeName)
                ?? database.CreateCollection(mapping.CollectionName, global::Couchbase.Lite.Collection.DefaultScopeName);
            var repository = new TagDocumentRepository();
            repository.Initialize(typeof(TagDocument), mapping.CollectionName, collection);
            return repository;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Builds the background-sync traversal policy from persisted scan settings, opening the
    /// sibling repositories on the catalog database like <see cref="CreateTagDocuments"/>.
    /// </summary>
    private static Func<ScanTraversalOptions>? CreateScanTraversalFactory(CatalogDocumentRepository catalog)
    {
        var appOptions = OpenSiblingRepository<AppOptionsDocument, AppOptionsDocumentRepository>(catalog);
        var scanRules = OpenSiblingRepository<ScanExclusionRuleDocument, ScanExclusionRuleDocumentRepository>(catalog);
        if (appOptions is null || scanRules is null)
        {
            return null;
        }

        return () => ScanSettingsApplicator.BuildTraversalOptions(
            appOptions.GetOrCreateAppOptions(),
            scanRules.GetOrdered());
    }

    private static Func<AiScanPolicy>? CreateAiScanPolicyFactory(CatalogDocumentRepository catalog)
    {
        var appOptions = OpenSiblingRepository<AppOptionsDocument, AppOptionsDocumentRepository>(catalog);
        var exclusions = OpenSiblingRepository<AiScanExclusionDocument, AiScanExclusionDocumentRepository>(catalog);
        if (appOptions is null || exclusions is null)
        {
            return null;
        }

        return () => new AiScanPolicy(
            exclusions.GetOrdered().Select(static entry => entry.MimeType),
            appOptions.GetOrCreateAppOptions().AiScanMaxFileSizeBytes);
    }

    private static TRepository? OpenSiblingRepository<TDocument, TRepository>(CatalogDocumentRepository catalog)
        where TDocument : class, new()
        where TRepository : RepositoryBase<TDocument>, new()
    {
        try
        {
            var database = catalog.Collection?.Database;
            if (database is null)
            {
                return null;
            }

            var mapping = (CouchbaseDocument?)typeof(TDocument)
                .GetCustomAttributes(typeof(CouchbaseDocument), inherit: false)
                .FirstOrDefault();
            if (mapping is null || string.IsNullOrWhiteSpace(mapping.CollectionName))
            {
                return null;
            }

            var collection = database.GetCollection(mapping.CollectionName, global::Couchbase.Lite.Collection.DefaultScopeName)
                ?? database.CreateCollection(mapping.CollectionName, global::Couchbase.Lite.Collection.DefaultScopeName);
            var repository = new TRepository();
            repository.Initialize(typeof(TDocument), mapping.CollectionName, collection);
            return repository;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Opens the location repository on the catalog database without changing
    /// the view-model constructor surface, matching <see cref="CreateTagDocuments"/>.
    /// </summary>
    private static LocationDocumentRepository? CreateLocationDocuments(CatalogDocumentRepository catalog)
    {
        try
        {
            var database = catalog.Collection?.Database;
            if (database is null)
            {
                return null;
            }

            var mapping = (CouchbaseDocument?)typeof(LocationDocument)
                .GetCustomAttributes(typeof(CouchbaseDocument), inherit: false)
                .FirstOrDefault();
            if (mapping is null || string.IsNullOrWhiteSpace(mapping.CollectionName))
            {
                return null;
            }

            var collection = database.GetCollection(mapping.CollectionName, global::Couchbase.Lite.Collection.DefaultScopeName)
                ?? database.CreateCollection(mapping.CollectionName, global::Couchbase.Lite.Collection.DefaultScopeName);
            var repository = new LocationDocumentRepository();
            repository.Initialize(typeof(LocationDocument), mapping.CollectionName, collection);
            return repository;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Opens the collections repository on the catalog database without changing
    /// the view-model constructor surface: persistence tests construct this type
    /// through a fixed-arity private constructor, so new services must be wired
    /// internally rather than as extra parameters.
    /// </summary>
    private static VirtualCollectionDocumentRepository? CreateCollectionDocuments(
        CatalogDocumentRepository catalog)
    {
        try
        {
            var database = catalog.Collection?.Database;
            if (database is null)
            {
                return null;
            }

            var mapping = (CouchbaseDocument?)typeof(VirtualCollectionDocument)
                .GetCustomAttributes(typeof(CouchbaseDocument), inherit: false)
                .FirstOrDefault();
            if (mapping is null || string.IsNullOrWhiteSpace(mapping.CollectionName))
            {
                return null;
            }

            var collection = database.GetCollection(mapping.CollectionName, global::Couchbase.Lite.Collection.DefaultScopeName)
                ?? database.CreateCollection(mapping.CollectionName, global::Couchbase.Lite.Collection.DefaultScopeName);
            var repository = new VirtualCollectionDocumentRepository();
            repository.Initialize(typeof(VirtualCollectionDocument), mapping.CollectionName, collection);
            return repository;
        }
        catch
        {
            return null;
        }
    }

    private MainWindowViewModel(
        IReadOnlyList<CatalogDocument> catalogEntries,
        IStringLocalizer? propertyValueLocalizer = null,
        MenuExtensionManager? menuExtensionManager = null,
        IMediaCacheStore? mediaCacheStore = null)
    {
        inMemoryCatalogEntries = catalogEntries?.ToList() ?? throw new ArgumentNullException(nameof(catalogEntries));
        this.propertyValueLocalizer = propertyValueLocalizer ?? new PropertyValueLocalizer();
        this.menuExtensionManager = menuExtensionManager ?? CreateEmptyMenuExtensionManager();
        shouldSeedDefaultCatalog = false;

        this.mediaCacheStore = mediaCacheStore ?? MediaCacheStore.Create();
        ownsMediaCacheStore = mediaCacheStore is null;
        mediaPreviewResolver = new MediaPreviewResolver(this.mediaCacheStore);
        mediaPreviewImages = new MediaPreviewImageService(mediaPreviewResolver);
        browserThumbnailProvider = new MediaCacheThumbnailProvider(mediaPreviewResolver, mediaPreviewImages);
        searchFieldProvider = new MediaCacheSearchFieldProvider(this.mediaCacheStore);

        treeNodes.Clear();
        foreach (var node in BuildTreeNodesFromEntries(inMemoryCatalogEntries)) treeNodes.Add(node);

        var allTreeNodes = FlattenNodes(TreeNodes).ToArray();
        treeNodesByKey = allTreeNodes.ToDictionary(static node => node.Key, StringComparer.Ordinal);
        RebuildMenuItems();
        SelectedTreeNode = TreeNodes.FirstOrDefault();
        RefreshBrowserItemsForSelection();
        RefreshTopMenuState();
        localizationSubscription = LocalizationObserver.Observe(this, static vm => vm.RefreshLocalization());
        AttachHistoryNotifications();
    }

    /// <summary>
    /// Wires the bounded history's notifications so capacity events reach the user. Without this the history
    /// silently drops its oldest entry and an operation that could not be recorded leaves Undo pointing at
    /// something else entirely.
    /// </summary>
    private void AttachHistoryNotifications()
    {
        if (undoManager is null)
        {
            return;
        }

        undoManager.MarkAsSaved();
        undoManager.ActionEvicted += OnHistoryActionEvicted;
        undoManager.ActionRejected += OnHistoryActionRejected;
    }

    public void RefreshLocalization()
    {
        if (isDisposed) return;
        RefreshPluginMenuServices(menuExtensionManager);
        OnPropertyChanged(nameof(BrowserDetailsColumns));
        RefreshDetailsHeaderMenuItems();
        RaiseToolbarItemsChanged();
        StatusText = DefaultStatusText;
        if (treeNodesByKey.TryGetValue(string.Empty, out var catalogRoot))
        {
            catalogRoot.Title = LocalizationService.Current.Get(UiKeys.CatalogRoot);
        }
        RefreshBrowserItemsForSelection();
    }

    public void Dispose()
    {
        quickFindCancellation?.Cancel();
        if (isDisposed) return;
        isDisposed = true;
        StopTransientStatusTimer();
        pluginCommandCancellation?.Cancel();
        metadataLifetime.Cancel();
        StopCaptureMetadataQueue();
        sizeMaintenanceLifetime.Cancel();
        sizeMaintenanceLifetime.Dispose();
        backgroundMediaSync?.Dispose();
        localizationSubscription.Dispose();
        if (SelectedTreeNode is { } selectedNode)
        {
            selectedNode.Children.CollectionChanged -= OnSelectedTreeChildrenChanged;
        }

        if (undoManager is not null)
        {
            undoManager.ActionEvicted -= OnHistoryActionEvicted;
            undoManager.ActionRejected -= OnHistoryActionRejected;

            // Disposing history disposes every retained action, which releases its cache pins. Doing this
            // here is what stops a discarded view model from pinning preview artifacts forever.
            undoManager.Dispose();
        }

        mediaPreviewImages.Dispose();
        if (ownsMediaCacheStore)
        {
            mediaCacheStore.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Starts an empty catalog on the application's working database. A new catalog provisions no database of
    /// its own: the working database is already open, and its content is replaced the same way opening a catalog
    /// replaces it, so File -> New does not depend on creating a new database file.
    /// </summary>
    public static MainWindowViewModel CreateNewCatalog(RepositoryManager repositoryManager)
    {
        ArgumentNullException.ThrowIfNull(repositoryManager);
        if (repositoryManager.For<CatalogDocument>() is not CatalogDocumentRepository repository)
        {
            throw new InvalidOperationException("Catalog repository must be CatalogDocumentRepository.");
        }

        if (repositoryManager.For<TagDocument>() is not TagDocumentRepository tags)
        {
            throw new InvalidOperationException("Tag repository must be TagDocumentRepository.");
        }

        var collections = repositoryManager.For<VirtualCollectionDocument>();
        DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            DeleteDocuments(repository.Collection, repository.GetAll().Select(static entry => entry.Id));
            DeleteDocuments(collections.Collection, collections.GetAll().Select(static collection => collection.Id));
            DeleteDocuments(tags.Collection, tags.GetAll().Select(static tag => tag.Id));
            repository.InvalidateSnapshot();
        });
        var catalog = new MainWindowViewModel(repository, new PropertyValueLocalizer(),
            CreateEmptyMenuExtensionManager(), shouldSeedDefaultCatalog: false, new CatalogUndoManager(repository));
        catalog.CompleteNewCatalog();
        return catalog;
    }

    private static void DeleteDocuments(Collection collection, IEnumerable<string> documentIds)
    {
        foreach (var id in documentIds)
        {
            using var document = collection.GetDocument(id);
            if (document is not null)
            {
                collection.Delete(document);
            }
        }
    }

    public static MainWindowViewModel CreateForInMemoryCatalog(
        IReadOnlyList<CatalogDocument> catalogEntries,
        IStringLocalizer? propertyValueLocalizer = null,
        MenuExtensionManager? menuExtensionManager = null,
        IMediaCacheStore? mediaCacheStore = null)
    {
        return new MainWindowViewModel(catalogEntries, propertyValueLocalizer, menuExtensionManager, mediaCacheStore);
    }

    /// <summary>
    /// Test seam: builds the view model over an initialized catalog repository without the app-start side
    /// effects (seeding, start counter) the production constructor implies.
    /// </summary>
    internal static MainWindowViewModel CreateForRepository(IRepository<CatalogDocument> catalogRepository)
    {
        ArgumentNullException.ThrowIfNull(catalogRepository);
        return new MainWindowViewModel(catalogRepository, new PropertyValueLocalizer(),
            CreateEmptyMenuExtensionManager(), shouldSeedDefaultCatalog: false);
    }

    /// <summary>Cached-thumbnail source for realized browser items.</summary>
    public IPreviewThumbnailProvider BrowserThumbnailProvider => browserThumbnailProvider;

    /// <summary>The store previews and captured metadata are read from.</summary>
    public IMediaCacheStore MediaCache => mediaCacheStore;

    /// <summary>
    /// The bounded undo/redo history for the open catalog, or null when the view model runs without one.
    /// </summary>
    /// <remarks>
    /// Exposed so a host can size the history and its per-action footprint budget, read the pending action
    /// names for menu tooltips, and observe capacity events. Snapshot capture and replay stay internal to the
    /// recorded actions; this is configuration and visibility, not a way to push arbitrary edits.
    /// </remarks>
    public CatalogUndoManager? UndoManager => undoManager;

    private static MenuExtensionManager CreateEmptyMenuExtensionManager()
    {
        return new MenuExtensionManager(Array.Empty<IMenuPluginCapability>());
    }

    private static bool RegisterAppStart(RepositoryManager repositoryManager)
    {
        var appOptionsRepository = (AppOptionsDocumentRepository)repositoryManager.For<AppOptionsDocument>();
        var options = appOptionsRepository.GetOrCreateAppOptions();
        options.AppStartCount++;
        appOptionsRepository.Save(AppOptionsDocument.DocumentId, options);
        return options.AppStartCount <= 1;
    }

    private ObservableCollection<BrowserTreeNode> treeNodes = new ObservableCollection<BrowserTreeNode>();
    public IReadOnlyList<BrowserTreeNode> TreeNodes => treeNodes;

    /// <summary>Visible details columns in the configured order.</summary>
    public IReadOnlyList<BrowserDetailsColumn> BrowserDetailsColumns =>
        DetailsColumnsCatalog.CreateVisibleColumns(detailsColumnSettings);

    /// <summary>
    /// Cached menu for the details list header. The item instances are mutated in place so an open
    /// context menu keeps its items while visibility changes.
    /// </summary>
    public IReadOnlyList<MainMenuItemViewModel> DetailsHeaderMenuItems => detailsHeaderMenuItems;

    public bool IsSaveEnabled => IsDirtyDocument;

    /// <summary>
    /// Whether at least one loaded file-format plugin can read files. Defaults to enabled so hosts that do
    /// not report plugin availability keep the commands usable.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCatalogCommand))]
    private bool isOpenEnabled = true;

    /// <summary>
    /// Whether at least one loaded file-format plugin can write files. Defaults to enabled so hosts that do
    /// not report plugin availability keep the commands usable.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCatalogAsCommand))]
    private bool isSaveAsEnabled = true;

    /// <summary>Applies the file-format capabilities the host currently has loaded.</summary>
    public void SetFileFormatAvailability(bool hasReadable, bool hasWritable, bool? hasRewritable = null)
    {
        hasRewritableFormat = hasRewritable ?? (hasReadable && hasWritable);
        IsOpenEnabled = hasReadable;
        IsSaveAsEnabled = hasWritable;
        RefreshTopMenuState();
    }

    /// <summary>
    /// Whether at least one write-only export format is loaded. Defaults to enabled so the command
    /// stays usable before the host reports exporter availability.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCatalogCommand))]
    private bool isExportEnabled = true;

    /// <summary>Applies the exporter availability the host currently reports.</summary>
    public void SetExportAvailability(bool hasExportable)
    {
        IsExportEnabled = hasExportable;
    }

    public bool IsDeleteEnabled => CanDeleteItem(null);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    private bool _canUndo;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RedoCommand))]
    private bool _canRedo;

    public bool IsPropertiesEnabled =>
        SelectedTreeNode?.Key.Length == 0
            ? ActivePane == ActivePane.Browser && SelectedBrowserItem is not null
            : SelectedBrowserItem is not null || SelectedTreeNode is not null;

    public string ProgressText => $"{ProgressValue}%";

    public bool IsTilesViewChecked => CurrentViewMode == BrowserViewMode.Tiles;

    public bool IsSmallIconsViewChecked => CurrentViewMode == BrowserViewMode.SmallIcons;

    public bool IsLargeIconsViewChecked => CurrentViewMode == BrowserViewMode.LargeIcons;

    public bool IsListViewChecked => CurrentViewMode == BrowserViewMode.List;

    public bool IsDetailsViewChecked => CurrentViewMode == BrowserViewMode.Details;

    public bool IsSortByNameChecked => IsSortMode(DetailsColumnsCatalog.NameId);

    public bool IsSortByTypeChecked => IsSortMode(DetailsColumnsCatalog.TypeId);

    public bool IsSortBySizeChecked => IsSortMode(DetailsColumnsCatalog.SizeId);

    public bool IsDetailsMode => CurrentViewMode == BrowserViewMode.Details;

    public bool IsListMode => CurrentViewMode == BrowserViewMode.List;

    public bool IsSmallIconsMode => CurrentViewMode == BrowserViewMode.SmallIcons;

    public bool IsLargeIconsMode => CurrentViewMode == BrowserViewMode.LargeIcons;

    public bool IsIconGridMode =>
        CurrentViewMode is BrowserViewMode.Tiles or BrowserViewMode.SmallIcons or BrowserViewMode.LargeIcons;

    public bool IsListLikeMode => !IsIconGridMode;

    public bool IsTilesMode => CurrentViewMode == BrowserViewMode.Tiles;

    public double BrowserIconFontSize => CurrentViewMode switch
    {
        BrowserViewMode.SmallIcons => 14,
        BrowserViewMode.LargeIcons => 24,
        BrowserViewMode.Tiles => 20,
        _ => 16
    };

    public double BrowserGridItemWidth => CurrentViewMode switch
    {
        BrowserViewMode.SmallIcons => 120,
        BrowserViewMode.LargeIcons => 170,
        BrowserViewMode.Tiles => 300,
        _ => 220
    };

    public double BrowserGridItemHeight => CurrentViewMode switch
    {
        BrowserViewMode.LargeIcons => 90,
        BrowserViewMode.Tiles => 80,
        _ => 60
    };

    public bool ShowDetailsColumns => CurrentViewMode == BrowserViewMode.Details;

    public IReadOnlyList<string> StatusTransitions => statusTransitions;

    public IReadOnlyList<int> ProgressTransitions => progressTransitions;

    public IReadOnlyList<MainMenuItemViewModel> TopMenuItems => topMenuItems;
    public IReadOnlyList<MainMenuItemViewModel> FileMenuItems => topMenuItems[0].Items;
    public IReadOnlyList<MainMenuItemViewModel> EditMenuItems => topMenuItems[1].Items;
    public IReadOnlyList<MainMenuItemViewModel> ViewMenuItems => topMenuItems[2].Items;
    public IReadOnlyList<MainMenuItemViewModel> ToolsMenuItems => topMenuItems[3].Items;
    public IReadOnlyList<MainMenuItemViewModel> HelpMenuItems => topMenuItems[4].Items;

    public IReadOnlyList<MainMenuItemViewModel> BrowserContextMenuItems => browserContextMenuItems;

    public IReadOnlyList<MainMenuItemViewModel> TreeContextMenuItems => treeContextMenuItems;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleBrowserItems))]
    private ObservableCollection<CatalogDocument> browserItems = [];

    [ObservableProperty] private string? selectedContentsNotice;

    [ObservableProperty] private bool showContentsNotScannedNotice;

    [ObservableProperty] private BrowserTreeNode? selectedTreeNode;

    [ObservableProperty] private CatalogDocument? selectedBrowserItem;
    [ObservableProperty] private System.Collections.IList selectedBrowserItems = new List<CatalogDocument>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTilesViewChecked))]
    [NotifyPropertyChangedFor(nameof(IsSmallIconsViewChecked))]
    [NotifyPropertyChangedFor(nameof(IsLargeIconsViewChecked))]
    [NotifyPropertyChangedFor(nameof(IsListViewChecked))]
    [NotifyPropertyChangedFor(nameof(IsDetailsViewChecked))]
    [NotifyPropertyChangedFor(nameof(IsDetailsMode))]
    [NotifyPropertyChangedFor(nameof(IsListMode))]
    [NotifyPropertyChangedFor(nameof(IsSmallIconsMode))]
    [NotifyPropertyChangedFor(nameof(IsLargeIconsMode))]
    [NotifyPropertyChangedFor(nameof(IsIconGridMode))]
    [NotifyPropertyChangedFor(nameof(IsListLikeMode))]
    [NotifyPropertyChangedFor(nameof(IsTilesMode))]
    [NotifyPropertyChangedFor(nameof(BrowserIconFontSize))]
    [NotifyPropertyChangedFor(nameof(BrowserGridItemWidth))]
    [NotifyPropertyChangedFor(nameof(BrowserGridItemHeight))]
    [NotifyPropertyChangedFor(nameof(ShowDetailsColumns))]
    private BrowserViewMode currentViewMode = BrowserViewMode.Details;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSortByNameChecked))]
    [NotifyPropertyChangedFor(nameof(IsSortByTypeChecked))]
    [NotifyPropertyChangedFor(nameof(IsSortBySizeChecked))]
    private string currentSortMode = "Name";

    /// <summary>Whether the active browser sort runs from highest to lowest.</summary>
    [ObservableProperty]
    private bool isSortDescending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusBarShown))]
    private bool isStatusBarVisible = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusBarShown))]
    [NotifyPropertyChangedFor(nameof(IsCatalogInteractionEnabled))]
    private bool isCatalogLoading;

    partial void OnIsCatalogLoadingChanged(bool value) => RefreshTopMenuState();

    public bool IsStatusBarShown => IsStatusBarVisible || IsCatalogLoading;
    public bool IsCatalogInteractionEnabled => !IsCatalogLoading;

    [ObservableProperty] private bool isDirtyDocument;

    private static readonly TimeSpan TransientStatusDuration = TimeSpan.FromSeconds(4);
    private IDisposable? transientStatusTimer;
    private string statusText = DefaultStatusText;
    private object? commandHintOwner;
    private string? commandHint;

    public string DisplayStatusText => commandHint ?? StatusText;

    public void ShowCommandHint(object owner, string description)
    {
        if (isDisposed || IsProgressVisible || pluginCommandCancellation is not null)
        {
            return;
        }

        commandHintOwner = owner;
        commandHint = description;
        OnPropertyChanged(nameof(DisplayStatusText));
    }

    public void ClearCommandHint(object owner)
    {
        if (ReferenceEquals(commandHintOwner, owner))
        {
            ResetCommandHint();
            OnPropertyChanged(nameof(DisplayStatusText));
        }
    }

    private void ResetCommandHint()
    {
        commandHintOwner = null;
        commandHint = null;
    }

    public string StatusText
    {
        get => statusText;
        set
        {
            StopTransientStatusTimer();
            PublishStatusText(value);
        }
    }

    public void ShowTransientStatus(string message)
    {
        if (isDisposed || IsProgressVisible || pluginCommandCancellation is not null)
        {
            return;
        }

        StopTransientStatusTimer();
        transientStatusTimer = DispatcherTimer.RunOnce(() =>
        {
            StopTransientStatusTimer();
            SetProperty(ref statusText, DefaultStatusText, nameof(StatusText));
            OnPropertyChanged(nameof(DisplayStatusText));
        }, TransientStatusDuration);
        PublishStatusText(message);
    }

    private void PublishStatusText(string value)
    {
        ResetCommandHint();
        SetProperty(ref statusText, value, nameof(StatusText));
        OnPropertyChanged(nameof(DisplayStatusText));
    }

    private void StopTransientStatusTimer()
    {
        transientStatusTimer?.Dispose();
        transientStatusTimer = null;
    }

    [ObservableProperty] private bool isProgressVisible;

    [ObservableProperty] private int progressValue;

    [ObservableProperty] private CatalogDocument? clipboardItem;

    [ObservableProperty] private string? currentCatalogPath;

    public string? CurrentCatalogFormatId { get; private set; }

    partial void OnCurrentCatalogPathChanged(string? value)
    {
        CurrentCatalogFormatId = null;

        if (openCatalogState is { } state)
        {
            state.Path = value;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeleteEnabled))]
    private ActivePane activePane = ActivePane.Browser;

    partial void OnActivePaneChanged(ActivePane value)
    {
        RefreshTopMenuState();
        OnPropertyChanged(nameof(IsDeleteEnabled));
        DeleteItemCommand.NotifyCanExecuteChanged();
        RenameItemCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsPropertiesEnabled));
        OpenPropertiesCommand.NotifyCanExecuteChanged();
    }

    public bool IsCopyEnabled => SelectedBrowserItem is not null;

    public bool IsPasteEnabled => ClipboardItem is not null;

    public bool IsCutEnabled => SelectedBrowserItem is not null;

    [RelayCommand]
    private void FindCatalog()
    {
        IsQuickFilterOpen = true;
        FindCatalogRequested?.Invoke(this, EventArgs.Empty);
    }

    public CatalogFindDialogViewModel CreateCatalogFindDialogViewModel() =>
        new(GetAllCatalogEntries(), NavigateToFindResult, searchFieldProvider);

    [RelayCommand]
    private void AdvancedFindCatalog() => AdvancedFindRequested?.Invoke(
        this, new AdvancedFindDialogRequestedEventArgs { Dialog = CreateAdvancedCatalogFindDialogViewModel() });

    public AdvancedCatalogFindDialogViewModel CreateAdvancedCatalogFindDialogViewModel()
    {
        var entries = ProjectLocations(GetAllCatalogEntries());
        var (lookup, metadataKeys) = BuildAdvancedFindMetadata();
        return new AdvancedCatalogFindDialogViewModel(
            entries,
            NavigateToFindResult,
            lookup,
            metadataKeys,
            DiscoverCustomPropertyKeys(entries),
            DiscoverStatusValues(entries),
            collectionService,
            () =>
            {
                MarkCatalogEdited(isUndoRecorded: false);
                RefreshCollectionsMenuItems();
            },
            SelectedTreeNode?.Key,
            BuildContributedSearchFields(),
            searchFieldProvider);
    }

    private IReadOnlyList<ContributedSearchFieldDefinition> BuildContributedSearchFields() =>
        catalogFeatures?.GetAdvancedSearchFields()
            .Select(field => new ContributedSearchFieldDefinition(
                field.Key,
                field.Title,
                document => field.Matches(ToCatalogEntry(document)),
                field.SelectValue is null
                    ? null
                    : document => field.SelectValue(ToCatalogEntry(document))))
            .ToArray() ?? [];

    private (AdvancedCatalogSearchService.MetadataLookup? Lookup, IReadOnlyList<string> Keys) BuildAdvancedFindMetadata()
    {
        IReadOnlyList<MediaCacheRecord> records;
        try
        {
            records = mediaCacheStore.GetAllRecords();
        }
        catch
        {
            records = [];
        }

        if (records.Count == 0)
        {
            return (null, []);
        }

        var keys = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var byEntry = new Dictionary<string, IReadOnlyList<MediaCacheRecord>>(StringComparer.Ordinal);
        foreach (var group in records
            .Where(static record => !string.IsNullOrWhiteSpace(record.EntryId))
            .GroupBy(static record => record.EntryId, StringComparer.Ordinal))
        {
            var list = (IReadOnlyList<MediaCacheRecord>)group.ToList();
            byEntry[group.Key] = list;
            foreach (var record in list)
            {
                foreach (var field in record.SchemaFields)
                {
                    if (!string.IsNullOrWhiteSpace(field.Key))
                    {
                        keys.Add(field.Key);
                    }
                }

                foreach (var value in record.Metadata)
                {
                    if (!string.IsNullOrWhiteSpace(value.Key))
                    {
                        keys.Add(value.Key);
                    }
                }
            }
        }

        AdvancedCatalogSearchService.MetadataLookup lookup = document =>
        {
            if (string.IsNullOrWhiteSpace(document.Id) || !byEntry.TryGetValue(document.Id, out var entryRecords))
            {
                return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            }

            return MediaEntryMetadataProjection.ProjectForSearch(document, entryRecords)
                .GroupBy(field => field.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => group.Skip(1).Any() ? group.Select(field => field.Value).ToArray() : group.First().Value,
                    StringComparer.OrdinalIgnoreCase);
        };
        return (lookup, keys.ToArray());
    }

    private static IReadOnlyList<string> DiscoverCustomPropertyKeys(IReadOnlyList<CatalogDocument> entries)
    {
        var keys = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            foreach (var property in entry.Properties)
            {
                if (!string.IsNullOrWhiteSpace(property.Key))
                {
                    keys.Add(property.Key);
                }
            }
        }

        return keys.ToArray();
    }

    private static IReadOnlyList<string> DiscoverStatusValues(IReadOnlyList<CatalogDocument> entries)
    {
        var values = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (!string.IsNullOrWhiteSpace(entry.Status))
            {
                values.Add(entry.Status);
            }
        }

        return values.ToArray();
    }

    public string? ResolveAddToListParentId(AddToListTargetPlacement placement, string? targetParentId)
    {
        if (placement == AddToListTargetPlacement.NewMedia)
        {
            return null;
        }

        var parentId = targetParentId ?? DropDestination.LibraryRootId;
        if (parentId != DropDestination.LibraryRootId)
        {
            return parentId;
        }

        var library = catalogRepository?.Get(parentId)
            ?? inMemoryCatalogEntries?.Find(entry => entry.Id == parentId);
        return library is not null && IsTreeVisibleType(library) ? parentId : null;
    }

    public IReadOnlyList<CatalogDocument> GetAllCatalogEntries() =>
        catalogRepository?.GetAll() ?? (IReadOnlyList<CatalogDocument>)(inMemoryCatalogEntries?.ToArray() ?? []);

    /// <summary>
    /// Re-publishes the account folders of this catalog from live connector snapshots. Connected
    /// accounts refresh folder properties and entries; disconnected folders keep their entries and
    /// are marked sign-in required. Folders never move and are never deleted here.
    /// </summary>
    public async Task SyncAccountFoldersToCatalogAsync(
        IEnumerable<SDK.Capabilities.Accounts.IAccountSession> sessions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        var entries = GetAllCatalogEntries();
        var folders = SkyCD.Presentation.Accounts.CatalogAccountReader.ReadAccountFolders(entries);
        if (folders.Count == 0)
        {
            return;
        }

        var byDocumentId = entries.ToDictionary(static document => document.Id, StringComparer.Ordinal);
        var changed = false;
        foreach (var session in sessions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SDK.Capabilities.Accounts.AccountSessionStatus status;
            try
            {
                status = await CatalogPropertyProtection.RunForAccountAsync(session,
                    () => session.GetStatusAsync(cancellationToken));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                continue;
            }

            var folder = folders.FirstOrDefault(candidate =>
                string.Equals(candidate.ProviderId, status.ProviderId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(candidate.AccountKey, status.AccountId, StringComparison.OrdinalIgnoreCase));
            if (folder is null || !byDocumentId.TryGetValue(folder.FolderId, out var document))
            {
                continue;
            }

            if (!status.IsConnected)
            {
                document.Properties.TryGetValue(SkyCD.Presentation.Accounts.CatalogAccountReader.ConnectedKey, out var connectedValue);
                if (!Equals(connectedValue, false))
                {
                    document.Properties[SkyCD.Presentation.Accounts.CatalogAccountReader.ConnectedKey] = false;
                    PersistCatalogDocument(document);
                    changed = true;
                }

                continue;
            }

            var plan = SkyCD.Presentation.Accounts.AccountCatalogBuilder.BuildPlan(status);
            var rebuilt = SkyCD.Presentation.Accounts.AccountCatalogBuilder.BuildDocuments(plan, document.ParentId);
            foreach (var rebuiltDocument in rebuilt)
            {
                PersistCatalogDocument(rebuiltDocument);
            }

            changed = true;
        }

        if (changed)
        {
            RefreshTreeNodes();
            RefreshBrowserItemsForSelection();
            MarkCatalogEdited(isUndoRecorded: false);
        }
    }

    /// <summary>Marks one account folder disconnected without deleting it or its entries.</summary>
    public void MarkAccountFolderDisconnected(string providerId, string accountKey)
    {
        var folders = SkyCD.Presentation.Accounts.CatalogAccountReader.ReadAccountFolders(GetAllCatalogEntries());
        var folder = folders.FirstOrDefault(candidate =>
            string.Equals(candidate.ProviderId, providerId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(candidate.AccountKey, accountKey, StringComparison.OrdinalIgnoreCase));
        if (folder is null)
        {
            return;
        }

        var entries = GetAllCatalogEntries();
        var document = entries.FirstOrDefault(candidate => string.Equals(candidate.Id, folder.FolderId, StringComparison.Ordinal));
        if (document is null)
        {
            return;
        }

        document.Properties[SkyCD.Presentation.Accounts.CatalogAccountReader.ConnectedKey] = false;
        PersistCatalogDocument(document);
        RefreshTreeNodes();
        RefreshBrowserItemsForSelection();
        MarkCatalogEdited(isUndoRecorded: false);
    }

    private void PersistCatalogDocument(CatalogDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (catalogRepository is not null)
        {
            catalogRepository.Save(document.Id, document);
            return;
        }

        if (inMemoryCatalogEntries is not null)
        {
            var index = inMemoryCatalogEntries.FindIndex(candidate =>
                string.Equals(candidate.Id, document.Id, StringComparison.Ordinal));
            if (index >= 0)
            {
                inMemoryCatalogEntries[index] = document;
            }
            else
            {
                inMemoryCatalogEntries.Add(document);
            }
        }
    }

    private void NavigateToFindResult(CatalogFindResult result)
    {
        var document = result.Document;
        var nodeKey = IsTreeVisibleType(document) ? document.Id : document.ParentId ?? string.Empty;
        if (!treeNodesByKey.TryGetValue(nodeKey, out var node)) return;

        ExpandAncestors(node.Key);
        SelectedTreeNode = node;
        if (!IsTreeVisibleType(document))
        {
            SelectedBrowserItem = BrowserItems.FirstOrDefault(item =>
                string.Equals(item.Id, document.Id, StringComparison.Ordinal));
        }
    }

    private void ExpandAncestors(string nodeKey)
    {
        var current = FindParentTreeNode(TreeNodes, nodeKey);
        while (current is not null)
        {
            current.IsExpanded = true;
            current = FindParentTreeNode(TreeNodes, current.Key);
        }
    }

    [RelayCommand]
    private void NewCatalog()
    {
        if (NewCatalogRequested is not null)
        {
            NewCatalogRequested.Invoke(this, EventArgs.Empty);
            return;
        }

        CompleteNewCatalog();
    }

    public void CompleteNewCatalog()
    {
        StopCaptureMetadataQueue();
        inMemoryCatalogEntries?.Clear();
        commentsByObjectKey.Clear();
        addedItemsByNodeKey.Clear();
        deletedItemNamesByNodeKey.Clear();
        renamedBrowserItemNamesByNodeKey.Clear();
        CurrentCatalogPath = null;
        SelectedBrowserItem = null;
        SelectedBrowserItems = new List<CatalogDocument>();
        ClipboardItem = null;

        // History describes edits to the catalog that was open. Carrying it into a new catalog would let Undo
        // write records into a database they no longer belong to, and would keep preview artifacts pinned for
        // entries that no longer exist.
        ResetUndoHistory();

        RefreshTreeNodes();
        RefreshBrowserItemsForSelection();
        undoManager?.MarkAsSaved();
        IsDirtyDocument = false;
        ShowTransientStatus(LocalizationService.Current.Get(TextKeys.CreatedANewCatalog));
    }

    /// <summary>Drops all undo/redo entries and releases the cache pins they held.</summary>
    private void ResetUndoHistory()
    {
        if (undoManager is null)
        {
            return;
        }

        undoManager.Clear();
        previewArtifactReclaimPending = false;
        ReclaimUnreferencedPreviewArtifacts();
        UpdateUndoRedoState();
    }

    [RelayCommand(CanExecute = nameof(IsOpenEnabled))]
    private void OpenCatalog()
    {
        if (OpenCatalogRequested is not null)
        {
            OpenCatalogRequested.Invoke(this, EventArgs.Empty);
            return;
        }

        CompleteOpenCatalog();
    }

    public string BeginCatalogLoad()
    {
        var previousStatus = transientStatusTimer is null ? StatusText : DefaultStatusText;
        IsCatalogLoading = true;
        StartOperation(LocalizationService.Current.Get(TextKeys.LoadingCatalog));
        return previousStatus;
    }

    public void ReportCatalogLoadProgress(int value)
    {
        if (!IsCatalogLoading) return;
        SetProgress(Math.Max(ProgressValue, Math.Clamp(value, 0, 100)),
            LocalizationService.Current.Get(value < 50 ? TextKeys.ParsingCatalog :
                value < 95 ? TextKeys.UpdatingIndexes : TextKeys.UpdatingBrowser));
    }

    public void EndCatalogLoad()
    {
        IsCatalogLoading = false;
        IsProgressVisible = false;
        ProgressValue = 0;
    }

    public void CompleteOpenCatalog()
    {
        // Opening a different catalog invalidates every recorded edit: the snapshots refer to records of the
        // catalog that was open, and undoing one against the newly opened database would be meaningless.
        ResetUndoHistory();

        StartOperation(LocalizationService.Current.Get(TextKeys.LoadingCatalog));
        SetProgress(35, LocalizationService.Current.Get(TextKeys.ParsingCatalog));
        SetProgress(80, LocalizationService.Current.Get(TextKeys.UpdatingBrowser));
        CompleteOperation();

        undoManager?.MarkAsSaved();
        IsDirtyDocument = false;
    }

    [RelayCommand(CanExecute = nameof(IsSaveEnabled))]
    private void SaveCatalog()
    {
        if (SaveCatalogRequested is not null)
        {
            SaveCatalogRequested.Invoke(this, EventArgs.Empty);
            return;
        }

        if (string.IsNullOrWhiteSpace(CurrentCatalogPath))
        {
            StatusText = LocalizationService.Current.Get(TextKeys.UseSaveAsToSelectFileLocation);
            return;
        }

        CompleteSaveCatalog(CurrentCatalogPath);
    }

    public void CompleteSaveCatalog(string filePath, string? formatId = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        StartOperation(LocalizationService.Current.Get(TextKeys.SavingCatalog));
        SetProgress(40, LocalizationService.Current.Get(TextKeys.ParsingItems));
        SetProgress(90, LocalizationService.Current.Get(TextKeys.UpdatingIndexes));
        CompleteOperation();

        CurrentCatalogPath = filePath;
        CurrentCatalogFormatId = formatId;
        ShowTransientStatus(LocalizationService.Current.Format(TextKeys.SavedCatalogTo, GetDisplayFileName(filePath)));
        undoManager?.MarkAsSaved();
        IsDirtyDocument = false;
    }

    [RelayCommand(CanExecute = nameof(IsSaveAsEnabled))]
    private void SaveCatalogAs()
    {
        if (SaveCatalogAsRequested is not null)
        {
            SaveCatalogAsRequested.Invoke(this, EventArgs.Empty);
            return;
        }

        CompleteSaveCatalogAs("catalog.scd");
    }

    public void CompleteSaveCatalogAs(string filePath, string? formatId = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        StartOperation(LocalizationService.Current.Get(TextKeys.SavingCatalog));
        SetProgress(50, LocalizationService.Current.Get(TextKeys.ParsingItems));
        SetProgress(95, LocalizationService.Current.Get(TextKeys.UpdatingIndexes));
        CompleteOperation();

        CurrentCatalogPath = filePath;
        CurrentCatalogFormatId = formatId;
        ShowTransientStatus(LocalizationService.Current.Format(TextKeys.SavedCatalogAs, GetDisplayFileName(filePath)));
        undoManager?.MarkAsSaved();
        IsDirtyDocument = false;
    }

    [RelayCommand(CanExecute = nameof(IsExportEnabled))]
    private void ExportCatalog() => ExportCatalogRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand(CanExecute = nameof(IsPropertiesEnabled))]
    private void OpenProperties() => ShowProperties(null);

    private void ShowProperties(string? initialDetailsTabKey)
    {
        if (!IsPropertiesEnabled)
        {
            return;
        }

        if (!TryBuildPropertiesDialog(out var dialog, initialDetailsTabKey))
        {
            StatusText = LocalizationService.Current.Get(TextKeys.UnknownSelectedObject);
            return;
        }

        var isTreeProperties = ActivePane == ActivePane.Tree && SelectedTreeNode is not null;
        var selectedId = isTreeProperties
            ? SelectedTreeNode?.Key
            : SelectedBrowserItem?.Id ?? SelectedTreeNode?.Key;

        if (selectedId is not null && GetInternetSource(selectedId) is { } source)
        {
            dialog.InternetSourceSyncMinutes = InternetSourceRefreshSettings.ReadInterval(source);
            dialog.HasInternetSourceSettings = true;
            if (source.Properties.TryGetValue(InternetSourceRefreshSettings.ErrorKey, out var refreshError))
            {
                dialog.InternetSourceSyncError = refreshError as string;
            }
        }

        if (PropertiesRequested is not null && selectedId is not null &&
            FindCatalogDocument(selectedId) is { Type: CatalogDocumentType.File } file)
        {
            dialog.InitializePreview(new EntryPreviewViewModel(mediaPreviewResolver, mediaPreviewImages, propertyValueLocalizer), file);
        }

        var originalName = dialog.Name;
        var originalComments = dialog.Comments;
        var originalSyncMinutes = dialog.InternetSourceSyncMinutes;
        PropertiesRequested?.Invoke(this, new PropertiesDialogRequestedEventArgs
        {
            Dialog = dialog,
            Complete = (accepted, comments) =>
            {
                if (!accepted)
                {
                    return;
                }

                var changed = false;
                var hasStoredDocument = false;
                var hasUntrackedChange = false;
                RunCatalogEdit(LocalizationService.Current.Get(TextKeys.Properties), () =>
                {
                    if (selectedId is not null)
                    {
                        var storedDocument = catalogRepository?.Get(selectedId);
                        hasStoredDocument = storedDocument is not null;
                        var document = storedDocument
                            ?? inMemoryCatalogEntries?.FirstOrDefault(item => item.Id == selectedId);
                        if (document is not null)
                        {
                            var previous = document.Properties;
                            var edits = dialog.BuildPropertyEdits(previous);
                            if (dialog.HasInternetSourceSettings && dialog.InternetSourceSyncMinutes != originalSyncMinutes)
                            {
                                edits[InternetSourceRefreshSettings.IntervalKey] = (int)dialog.InternetSourceSyncMinutes;
                            }
                            if (!string.Equals(comments, originalComments, StringComparison.Ordinal))
                            {
                                edits["Comment"] = comments;
                            }

                            var properties = new PropertiesCollection(edits);
                            if (!previous.SequenceEqual(properties))
                            {
                                var updated = document.WithProperties(properties);
                                if (catalogRepository is not null)
                                {
                                    catalogRepository.Save(updated.Id, updated);
                                }
                                else if (inMemoryCatalogEntries is not null)
                                {
                                    var index = inMemoryCatalogEntries.IndexOf(document);
                                    if (index >= 0)
                                    {
                                        inMemoryCatalogEntries[index] = updated;
                                    }
                                }

                                undoManager?.RecordPropertyChanges(updated, previous);
                                changed = true;
                            }
                        }
                    }
                    if (dialog.HasTagsTab && tagService is not null && catalogRepository is not null
                        && !isTreeProperties && selectedId is not null)
                    {
                        var oldTagIds = tagService.GetEntryTagIds(selectedId);
                        var newTagIds = dialog.GetAssignedTagIds();
                        if (!oldTagIds.SequenceEqual(newTagIds, StringComparer.Ordinal))
                        {
                            tagService.SetEntryTags(selectedId, newTagIds);
                            var tagged = catalogRepository.Get(selectedId);
                            if (tagged is not null)
                            {
                                undoManager?.RecordTagsChange(tagged, oldTagIds, newTagIds);
                            }

                            changed = true;
                        }
                    }
                    if (!string.Equals(dialog.Name, originalName, StringComparison.Ordinal))
                    {
                        changed |= ApplyBrowserItemRenameIfNeeded(dialog, selectedId);
                    }

                    if (!string.Equals(comments, originalComments, StringComparison.Ordinal))
                    {
                        commentsByObjectKey[dialog.ObjectKey] = comments;
                        hasUntrackedChange = !hasStoredDocument;
                        changed = true;
                    }
                });
                if (changed)
                {
                    UpdateUndoRedoState();
                    RefreshBrowserItemsForSelection();
                    RefreshTagsMenuItems();
                    MarkCatalogEdited(isUndoRecorded: !hasUntrackedChange);
                }

                StatusText = DefaultStatusText;
            }
        });
    }

    [RelayCommand]
    private void ExitApplication()
    {
        StatusText = LocalizationService.Current.Get(TextKeys.ExitRequested);
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    private void MarkCatalogEdited(bool isUndoRecorded)
    {
        if (!isUndoRecorded)
        {
            undoManager?.History.InvalidateSavedRevision();
        }

        IsDirtyDocument = undoManager?.IsDirty ?? true;
    }

    private void UpdateUndoRedoState()
    {
        CanUndo = undoManager?.CanUndo ?? false;
        CanRedo = undoManager?.CanRedo ?? false;
    }

    private void RunCatalogEdit(string displayName, Action apply)
    {
        undoManager?.BeginTransaction(displayName);
        try
        {
            if (catalogRepository is not null)
            {
                DatabaseGate.InBatch(catalogRepository.Collection.Database, apply);
            }
            else
            {
                apply();
            }
            undoManager?.CommitTransaction();
        }
        catch
        {
            undoManager?.RollbackTransaction();
            throw;
        }
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task Undo()
    {
        if (undoManager?.CanUndo != true)
        {
            return;
        }

        var actionName = undoManager.UndoActionName;
        var selectedIds = GetSelectedBrowserItems().Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        try
        {
            await undoManager.UndoAsync();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The history has already put the action back on the undo stack, so state is consistent; what
            // must not happen is an exception escaping a command into the dispatcher.
            UpdateUndoRedoState();
            StatusText = LocalizationService.Current.Format(TextKeys.UndoFailed, exception.Message);
            return;
        }

        // Rebind the logical selection to fresh repository instances after replay.
        SelectedBrowserItem = null;
        SelectedBrowserItems = new List<CatalogDocument>();

        UpdateUndoRedoState();
        RefreshTreeNodes();
        RevealRestoredTreeNode();
        RefreshBrowserItemsForSelection();
        RestoreHistorySelection(selectedIds);
        RefreshTagsMenuItems();
        RefreshCollectionsMenuItems();
        IsDirtyDocument = undoManager.IsDirty;
        openCatalogState?.NotifyLiveSourceFoldersChanged();
        ShowTransientStatus(LocalizationService.Current.Format(TextKeys.UndoCompleted, actionName ?? string.Empty));
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private async Task Redo()
    {
        if (undoManager is null)
        {
            return;
        }

        var actionName = undoManager.RedoActionName;
        var selectedIds = GetSelectedBrowserItems().Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        try
        {
            await undoManager.RedoAsync();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            UpdateUndoRedoState();
            StatusText = LocalizationService.Current.Format(TextKeys.RedoFailed, exception.Message);
            return;
        }

        SelectedBrowserItem = null;
        SelectedBrowserItems = new List<CatalogDocument>();

        UpdateUndoRedoState();
        RefreshTreeNodes();
        RefreshBrowserItemsForSelection();
        RestoreHistorySelection(selectedIds);
        RefreshTagsMenuItems();
        RefreshCollectionsMenuItems();
        IsDirtyDocument = undoManager.IsDirty;
        openCatalogState?.NotifyLiveSourceFoldersChanged();
        ShowTransientStatus(LocalizationService.Current.Format(TextKeys.RedoCompleted, actionName ?? string.Empty));
    }

    private void RestoreHistorySelection(IReadOnlySet<string> selectedIds)
    {
        var selected = BrowserItems.Where(item => selectedIds.Contains(item.Id)).ToList();
        SelectedBrowserItems = selected;
        SelectedBrowserItem = selected.FirstOrDefault();
    }

    /// <summary>
    /// Runs a media cache retention pass that treats history-pinned entries as still present.
    /// </summary>
    /// <remarks>
    /// A deleted entry whose snapshot is still in undo history is not an orphan: restoring it brings back the
    /// same id, name and ancestor chain, which is exactly what the cache fingerprint is built from. Reclaiming
    /// its previews early would leave the restored entry pointing at artifacts that no longer exist. Once
    /// history evicts that snapshot the pin is released and this pass reclaims the records; blob files are
    /// reclaimed by compaction, which is left to explicit maintenance rather than run inline on the UI thread.
    /// </remarks>
    public MediaCacheCleanupResult? ReclaimUnreferencedPreviewArtifacts()
    {
        if (mediaCacheStore is null)
        {
            return null;
        }

        var pins = undoManager?.CachePins;
        return mediaCacheStore.EnforceRetention(
            new MediaCacheRetentionPolicy(CompactAfterCleanup: false),
            entryExists: entryId => EntryExistsForRetention(entryId, pins));
    }

    private bool EntryExistsForRetention(string entryId, CatalogHistoryCachePins? pins)
    {
        if (pins?.IsPinned(entryId) == true)
        {
            return true;
        }

        if (catalogRepository is not null)
        {
            return catalogRepository.Get(entryId) is not null;
        }

        return inMemoryCatalogEntries?.Any(entry =>
            string.Equals(entry.Id, entryId, StringComparison.Ordinal)) == true;
    }

    private void OnHistoryActionEvicted(object? sender, UndoActionEvictedEventArgs e)
    {
        if (isDisposed) return;

        // The eviction released whatever that action pinned, so its previews are now reclaimable.
        previewArtifactReclaimPending = true;
        StatusText = LocalizationService.Current.Format(TextKeys.HistoryCapacityReached, e.DisplayName);
        UpdateUndoRedoState();
    }

    private void OnHistoryActionRejected(object? sender, UndoActionRejectedEventArgs e)
    {
        if (isDisposed) return;
        StatusText = LocalizationService.Current.Get(TextKeys.OperationNotUndoable);
        MarkCatalogEdited(isUndoRecorded: false);
        UpdateUndoRedoState();
    }

    [RelayCommand]
    private void AddItem()
    {
        AddToListRequested?.Invoke(this, EventArgs.Empty);
    }

    public CatalogDocument AddTitleOnlyMedia(string? mediaName, string? parentId, string? locationId = null)
    {
        var document = TitleOnlyMedia.Create(mediaName, parentId);
        if (!string.IsNullOrWhiteSpace(locationId))
        {
            document.Properties[CatalogLocationService.LocationPropertyKey] = locationId;
        }

        PublishImportedDocuments([document], CancellationToken.None);
        if (treeNodesByKey.TryGetValue(document.Id, out var node))
        {
            SelectedTreeNode = node;
        }

        return document;
    }

    public async Task<ScanPublishResult?> PublishStagedScanAsync(IStagingStore store, string sessionId, ScanPublishOptions? options = null,
        bool includeMetadata = true)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        var staged = store.GetStagedDocuments(sessionId);
        var cancellationToken = options?.CancellationToken ?? CancellationToken.None;
        var result = await PublishWithMetadataAsync(staged, enriched =>
        {
            if (catalogRepository is null)
            {
                PublishImportedDocuments(enriched, cancellationToken);
                store.DropSession(sessionId);
                return new ScanPublishResult
                {
                    GenerationId = $"gen-{Guid.NewGuid():N}",
                    PublishedDocumentsCount = enriched.Count,
                    PublishedDocuments = enriched
                };
            }

            return new CatalogScanPublisher().PublishStaged(
                store, sessionId, catalogRepository, options, undoManager?.History, enriched);
        }, null, cancellationToken, sessionId, describeNewFiles: true, includeMetadata: includeMetadata);

        UpdateUndoRedoState();
        RefreshTreeNodes();
        RefreshBrowserItemsForSelection();

        if (result.PublishedDocuments.Count > 0)
        {
            var rootImported = result.PublishedDocuments[0];
            SelectedBrowserItem = BrowserItems.FirstOrDefault(item =>
                string.Equals(item.Id, rootImported.Id, StringComparison.Ordinal) ||
                item.Name.Equals(rootImported.Name, StringComparison.OrdinalIgnoreCase));
            ShowTransientStatus(LocalizationService.Current.Format(TextKeys.Added, rootImported.Name));
            MarkCatalogEdited(result.IsUndoRecorded);
        }

        InvalidatePreviewImageCache();
        return result;
    }

    public async Task AddImportedDocumentsAsync(
        IReadOnlyList<CatalogDocument> documents,
        CancellationToken cancellationToken = default,
        IOperationProgress? progress = null,
        ScanTraversalOptions? traversal = null,
        bool includeMetadata = true)
    {
        ArgumentNullException.ThrowIfNull(documents);
        cancellationToken.ThrowIfCancellationRequested();
        if (documents.Count == 0)
        {
            return;
        }

        documents = await ApplyContentFiltersAsync(documents, progress, cancellationToken).ConfigureAwait(false);
        if (documents.Count == 0)
        {
            return;
        }

        await PublishWithMetadataAsync(documents, enriched =>
        {
            PublishImportedDocuments(enriched, cancellationToken);
            return true;
        }, progress, cancellationToken, describeNewFiles: true, traversal: traversal, includeMetadata: includeMetadata);
        InvalidatePreviewImageCache();
    }

    /// <summary>
    /// Appends scan errors to the comments of the catalog entries they affected.
    /// </summary>
    public int ApplyScanIssuesToComments(IReadOnlyList<ScanIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        if (issues.Count == 0)
        {
            return 0;
        }

        if (catalogRepository is not null)
        {
            var changed = ScanIssueComments.Apply(catalogRepository.GetAll(), issues);
            foreach (var document in changed)
            {
                catalogRepository.Save(document.Id, document);
            }

            if (changed.Count > 0)
            {
                RefreshBrowserItemsForSelection();
            }

            return changed.Count;
        }

        return inMemoryCatalogEntries is null ? 0 : ScanIssueComments.Apply(inMemoryCatalogEntries, issues).Count;
    }

    private async Task<T> PublishWithMetadataAsync<T>(
        IReadOnlyList<CatalogDocument> documents,
        Func<IReadOnlyList<CatalogDocument>, T> publish,
        IOperationProgress? progress,
        CancellationToken cancellationToken,
        string? sessionId = null,
        Func<bool>? canPublish = null,
        bool describeNewFiles = false,
        ScanTraversalOptions? traversal = null,
        bool includeMetadata = true)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, metadataLifetime.Token);
        var token = linked.Token;
        T result;
        string[] addedFileIds = [];
        await metadataPublicationGate.WaitAsync(token);
        try
        {
            while (true)
            {
                var existing = catalogRepository?.GetAll()
                    ?? (IReadOnlyList<CatalogDocument>)(inMemoryCatalogEntries?.ToArray() ?? []);
                var prepared = catalogRepository is null ? documents : new CatalogEntryMerger().Merge(documents, existing);
                var preparedIds = prepared.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
                var catalog = existing.Where(entry => !preparedIds.Contains(entry.Id)).Concat(prepared).ToArray();
                var workItems = new ConcurrentDictionary<string, IReadOnlyList<IndexedCatalogMember>>(StringComparer.Ordinal);
                var batchId = await StageMetadataAsync(prepared, catalog, progress, token, sessionId, traversal, workItems, includeMetadata);
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (catalogRepository is not null)
                    {
                        var current = new CatalogEntryMerger().Merge(documents, catalogRepository.GetAll());
                        if (!current.Select(entry => (entry.Id, entry.ParentId))
                            .SequenceEqual(prepared.Select(entry => (entry.Id, entry.ParentId))))
                        {
                            if (batchId is not null) mediaCacheStore.DiscardBatch(batchId);
                            continue;
                        }
                    }

                    if (canPublish is not null && !canPublish())
                    {
                        if (batchId is not null) mediaCacheStore.DiscardBatch(batchId);
                        return default!;
                    }

                    IReadOnlyList<MediaCacheRecord> stagedRecords =
                        batchId is null ? [] : mediaCacheStore.GetStagedRecords(batchId);
                    var enriched = IndexedCatalogEntries.AddToScan(documents, prepared, workItems, token);
                    result = publish(enriched);
                    if (batchId is not null)
                    {
                        try
                        {
                            mediaCacheStore.PublishBatch(batchId);
                            InvalidateMediaCatalogEffects();
                            try
                            {
                                ApplyPluginTags(stagedRecords, prepared);
                                RefreshBrowserItemsForSelection();
                            }
                            catch (Exception exception)
                            {
                                progress?.ReportWarning(exception.Message);
                            }
                        }
                        catch (Exception exception)
                        {
                            progress?.ReportWarning(exception.Message);
                            try
                            {
                                mediaCacheStore.DiscardBatch(batchId);
                            }
                            catch (Exception discardException)
                            {
                                progress?.ReportWarning(discardException.Message);
                            }
                        }
                    }
                    if (describeNewFiles && aiDescriptionService is not null)
                    {
                        var existingIds = existing.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
                        var published = result is ScanPublishResult scan ? scan.PublishedDocuments : prepared;
                        addedFileIds = published.Where(entry => entry.Type == CatalogDocumentType.File &&
                            preparedIds.Contains(entry.Id) && !existingIds.Contains(entry.Id)).Select(entry => entry.Id).ToArray();
                    }
                    break;
                }
                catch
                {
                    if (batchId is not null && !isDisposed) mediaCacheStore.DiscardBatch(batchId);
                    throw;
                }
            }
        }
        finally
        {
            metadataPublicationGate.Release();
        }

        await DescribeAddedFilesAsync(addedFileIds, progress, token);
        return result;
    }

    private async Task DescribeAddedFilesAsync(string[] entryIds, IOperationProgress? progress, CancellationToken cancellationToken)
    {
        if (entryIds.Length == 0 || aiDescriptionService is not { } service || cancellationToken.IsCancellationRequested)
            return;

        try
        {
            if (!service.GetProviderInfo().IsEnabled) return;

            var localization = LocalizationService.Current;
            var stage = localization.Get(UiKeys.AiDescriptionBatch);
            progress?.ReportStage(stage, stageCurrent: 0, stageTotal: entryIds.Length);
            IProgress<AiDescriptionBatchProgress>? descriptionProgress = progress is null ? null :
                new Progress<AiDescriptionBatchProgress>(item => progress.ReportItem(item.Item.Name,
                    stagePercentage: 100.0 * item.Completed / item.Total, stageCurrent: item.Completed, stageTotal: item.Total));
            var result = await Task.Run(() => service.GenerateBatchAsync(entryIds, regenerate: false,
                descriptionProgress, cancellationToken, attachOriginalFiles: true));
            var summary = localization.Format(TextKeys.AiDescriptionBatchSummary, result.GeneratedCount,
                result.SkippedCount, result.FailedCount, result.CancelledCount);
            if (result.FailedCount > 0) progress?.ReportWarning(summary, stage: stage);
            else progress?.ReportInfo(summary, stage: stage);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The catalog publication has already completed.
        }
        catch (Exception exception)
        {
            progress?.ReportWarning(LocalizationService.Current.Format(TextKeys.AiDescriptionBatchFailed, exception.Message));
        }
    }

    private async Task<string?> StageMetadataAsync(
        IReadOnlyList<CatalogDocument> documents,
        IReadOnlyList<CatalogDocument> catalog,
        IOperationProgress? progress,
        CancellationToken cancellationToken,
        string? sessionId,
        ScanTraversalOptions? traversal,
        ConcurrentDictionary<string, IReadOnlyList<IndexedCatalogMember>> workItems,
        bool includeMetadata = true)
    {
        var service = mediaMetadataService;
        var audioCdService = audioCdMetadataService is { CanCollect: true } ? audioCdMetadataService : null;

        if (!includeMetadata)
        {
            if (service?.CanCollect == true || audioCdService is not null)
            {
                progress?.ReportWarning(LocalizationService.Current.Get(UiKeys.ScanMetadataSkippedWarning));
            }

            return null;
        }

        var byId = catalog.ToDictionary(entry => entry.Id, StringComparer.Ordinal);
        IReadOnlyList<CatalogDocument> files = service is null
            ? []
            : documents.Where(entry => (service.CanCollect && HasLocalSource(entry, byId)) ||
                MagixRemoteMetadataSource.CanRead(entry)).ToArray();
        IReadOnlyList<AudioCdDiscRoot> discs = audioCdService is null
            ? []
            : AudioCdMetadataService.FindDiscRoots(documents);
        if (files.Count == 0 && discs.Count == 0)
        {
            return null;
        }

        string batchId;
        try
        {
            batchId = mediaCacheStore.BeginBatch(sessionId).BatchId;
        }
        catch (Exception exception)
        {
            progress?.ReportWarning(exception.Message);
            return null;
        }

        try
        {
            if (audioCdService is not null && discs.Count > 0)
            {
                progress?.ReportStage(LocalizationService.Current.Get(TextKeys.ReadingMediaMetadata));
                try
                {
                    await audioCdService.CollectAsync(documents, catalog, batchId, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    progress?.ReportWarning(exception.Message);
                }
            }

            async Task CollectFileAsync(CatalogDocument file, int index, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                progress?.ReportStage(LocalizationService.Current.Get(TextKeys.ReadingMediaMetadata),
                    stagePercentage: index * 100d / files.Count, stageCurrent: index, stageTotal: files.Count);
                progress?.ReportItem(file.Name);
                try
                {
                    var itemProgress = progress is null ? null : new Progress<MediaProgress>(value =>
                        progress.ReportStage(LocalizationService.Current.Get(TextKeys.ReadingMediaMetadata),
                            stagePercentage: (index + Math.Clamp(value.Fraction, 0, 1)) * 100d / files.Count,
                            stageCurrent: index, stageTotal: files.Count));
                    var thumbnailProgress = progress is IThumbnailProgress thumbnailTarget
                        ? new Progress<MediaThumbnail>(thumbnail => _ = thumbnailTarget.ReportThumbnail(thumbnail))
                        : null;
                    var outcome = await service!.CollectAsync(file, catalog, itemProgress, token, batchId, thumbnailProgress, progress);
                    if (outcome.Members.Count > 0)
                    {
                        workItems[file.Id] = outcome.Members;
                    }

                    if (outcome.SkipReason == MediaMetadataSkipReason.Failed)
                    {
                        progress?.ReportWarning(outcome.FailureReason ?? outcome.SkipReason.ToString(), itemPath: file.Name);
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    progress?.ReportWarning(exception.Message, itemPath: file.Name);
                }
            }

            var metadataWorkers = traversal is null
                ? 1
                : ScanConcurrencyResolver.ResolveMetadataWorkers(
                    traversal, Environment.ProcessorCount, cpuLoadSampler.Sample());

            if (metadataWorkers <= 1 || files.Count <= 1)
            {
                for (var index = 0; index < files.Count; index++)
                {
                    await Task.Yield();
                    await CollectFileAsync(files[index], index, cancellationToken);
                }
            }
            else
            {
                var completedCount = 0;
                await Parallel.ForEachAsync(
                    files,
                    new ParallelOptions
                    {
                        MaxDegreeOfParallelism = metadataWorkers,
                        CancellationToken = cancellationToken
                    },
                    async (file, token) =>
                    {
                        var index = Interlocked.Increment(ref completedCount) - 1;
                        await CollectFileAsync(file, index, token).ConfigureAwait(false);
                    });
            }

            return batchId;
        }
        catch
        {
            if (!isDisposed) mediaCacheStore.DiscardBatch(batchId);
            throw;
        }
    }

    private void PublishImportedDocuments(IReadOnlyList<CatalogDocument> documents, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (documents.Count == 0)
        {
            return;
        }

        var isUndoRecorded = false;
        if (catalogRepository is not null)
        {
            var result = new CatalogScanPublisher().PublishDirect(documents, catalogRepository,
                new ScanPublishOptions { CancellationToken = cancellationToken }, undoManager?.History);
            isUndoRecorded = result.IsUndoRecorded;
        }
        else if (inMemoryCatalogEntries is not null)
        {
            inMemoryCatalogEntries.AddRange(documents);
            CatalogSizeMaintenance.RecalculateAncestors(
                inMemoryCatalogEntries,
                documents.Select(static document => document.ParentId));
        }
        else
        {
            foreach (var doc in documents)
            {
                var parentKey = doc.ParentId ?? "library";
                if (!addedItemsByNodeKey.TryGetValue(parentKey, out var list))
                {
                    list = [];
                    addedItemsByNodeKey[parentKey] = list;
                }
                list.Add(doc);
            }
        }

        UpdateUndoRedoState();
        RefreshTreeNodes();
        RefreshBrowserItemsForSelection();

        var rootImported = documents[0];
        SelectedBrowserItem = BrowserItems.FirstOrDefault(item =>
            string.Equals(item.Id, rootImported.Id, StringComparison.Ordinal) ||
            item.Name.Equals(rootImported.Name, StringComparison.OrdinalIgnoreCase));
        MarkCatalogEdited(isUndoRecorded);
        ShowTransientStatus(LocalizationService.Current.Format(TextKeys.Added, rootImported.Name));
    }

    public void AddImportedItem(string? suggestedName)
    {
        var nodeKey = SelectedTreeNode?.Key;
        var itemName = string.IsNullOrWhiteSpace(suggestedName)
            ? $"Imported Item {DateTime.Now:HHmmss}"
            : suggestedName.Trim();

        var importedItem = new CatalogDocument
        {
            Id = $"imported-{Guid.NewGuid():N}",
            Name = itemName,
            ParentId = nodeKey,
            Type = CatalogDocumentType.Folder,
            Size = 0,
            ChildrenCount = 0,
            // A folder entered by hand has no measured contents; a zero here would claim an empty folder.
            Properties = new PropertiesCollection { [CatalogDocument.SizeKnownPropertyKey] = false }
        };

        PublishImportedDocuments([importedItem], CancellationToken.None);
    }

    /// <summary>
    /// Sets the Yes/No delete confirmation shown before catalog entries are deleted. The callback
    /// receives the dialog title and the question naming the selected items; when it is not set (for
    /// example in headless hosts or tests) deletion proceeds without prompting.
    /// </summary>
    public void SetDeleteConfirmation(Func<string, string, Task<bool>>? confirm) =>
        deleteConfirmation = confirm;

    [RelayCommand(CanExecute = nameof(CanDeleteItem))]
    private async Task DeleteItemAsync(object? parameter = null)
    {
        var targetPane = ResolveTargetPane(parameter);
        // No ConfigureAwait(false): the deletion below touches UI-bound state and must resume on the caller's context.
        if (deleteConfirmation is not null && !await ConfirmDeleteAsync(targetPane))
        {
            return;
        }

        try
        {
            if (targetPane == ActivePane.Tree)
            {
                await DeleteSelectedTreeNodeAsync();
            }
            else
            {
                await DeleteSelectedBrowserItemsAsync();
            }
        }
        catch (Exception exception)
        {
            EndDeleteProgress();
            StatusText = LocalizationService.Current.Format(TextKeys.DeleteFailed,
                exception.GetBaseException().Message);
        }
    }

    private async Task<bool> ConfirmDeleteAsync(ActivePane targetPane)
    {
        var localization = LocalizationService.Current;
        string question;
        if (targetPane == ActivePane.Tree)
        {
            if (SelectedTreeNode is not { } node || !CanDeleteTreeNode(node))
            {
                return true;
            }

            question = localization.Format(TextKeys.DeleteItemConfirm, node.Title);
        }
        else
        {
            var items = GetSelectedBrowserItems();
            if (items.Count == 0)
            {
                return true;
            }

            question = items.Count == 1
                ? localization.Format(TextKeys.DeleteItemConfirm, items[0].Name)
                : localization.Format(TextKeys.DeleteItemsConfirm, items.Count,
                    string.Join(", ", items.Take(3).Select(item => item.Name)));
        }

        return await deleteConfirmation!(localization.Get(TextKeys.DeleteItemsTitle), question)
            .ConfigureAwait(false);
    }

    public bool CanDeleteItem(object? parameter = null)
    {
        if (IsProgressVisible)
        {
            return false;
        }

        var targetPane = ResolveTargetPane(parameter);
        if (targetPane == ActivePane.Tree)
        {
            return CanDeleteTreeNode(SelectedTreeNode);
        }

        return GetSelectedBrowserItems().Count > 0;
    }

    private ActivePane ResolveTargetPane(object? parameter)
    {
        if (parameter is string str)
        {
            if (string.Equals(str, "tree", StringComparison.OrdinalIgnoreCase))
            {
                return ActivePane.Tree;
            }

            if (string.Equals(str, "list", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(str, "browser", StringComparison.OrdinalIgnoreCase))
            {
                return ActivePane.Browser;
            }
        }
        else if (parameter is ActivePane pane)
        {
            return pane;
        }

        return ActivePane;
    }

    private async Task DeleteSelectedBrowserItemsAsync()
    {
        var itemsToDelete = GetSelectedBrowserItems();
        if (itemsToDelete.Count == 0)
        {
            return;
        }

        var deletedNames = itemsToDelete.Select(item => item.Name).ToList();

        // Capture the index of the currently selected item before deletion
        // so we can restore focus to the next item at the same position.
        var selectedIndex = -1;
        for (var i = 0; i < BrowserItems.Count; i++)
        {
            if (ReferenceEquals(BrowserItems[i], SelectedBrowserItem))
            {
                selectedIndex = i;
                break;
            }
        }

        // The removed set includes every descendant, which the selection alone does not: recording only the
        // selection is what made undoing a folder deletion restore the folder and lose its contents.
        IReadOnlyList<CatalogDocument> removedDocuments;
        if (catalogRepository is not null)
        {
            StartOperation(LocalizationService.Current.Get(TextKeys.Deleting));
            removedDocuments = await Task.Run(() =>
                    DeleteCatalogEntriesFromRepository(itemsToDelete, new DeletionProgressReporter(this)))
                .ConfigureAwait(true);
            ForgetRemovedCatalogEntries(removedDocuments);
        }
        else if (inMemoryCatalogEntries is not null)
        {
            removedDocuments = await DeleteCatalogEntriesFromInMemoryAsync(itemsToDelete).ConfigureAwait(true);
        }
        else
        {
            var nodeKey = SelectedTreeNode?.Key ?? "library";
            if (!deletedItemNamesByNodeKey.TryGetValue(nodeKey, out var deletedNamesSet))
            {
                deletedNamesSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                deletedItemNamesByNodeKey[nodeKey] = deletedNamesSet;
            }

            foreach (var item in itemsToDelete)
            {
                deletedNamesSet.Add(item.Name);
            }

            removedDocuments = itemsToDelete;
        }

        EndDeleteProgress();

        // A refusal only counts when there is a history to refuse it; the in-memory view model has none and
        // must keep reporting a plain deletion.
        var deletionIsNotUndoable = undoManager is not null && !undoManager.RecordDeletion(removedDocuments);
        UpdateUndoRedoState();

        // Remove deleted items from BrowserItems directly instead of calling RefreshBrowserItemsForSelection()
        foreach (var item in itemsToDelete)
        {
            BrowserItems.Remove(item);
        }

        RefreshQuickFind();

        // Restore selection to the same position, or next available
        if (BrowserItems.Count > 0 && selectedIndex >= 0)
        {
            var index = Math.Min(selectedIndex, BrowserItems.Count - 1);
            SelectedBrowserItem = BrowserItems[index];
        }
        else
        {
            SelectedBrowserItem = null;
        }

        SelectedBrowserItems = SelectedBrowserItem is not null
            ? new List<CatalogDocument> { SelectedBrowserItem }
            : new List<CatalogDocument>();

        // A folder deleted here is a tree node too. Leaving it in the tree produces a node that points at a
        // record which no longer exists, and deleting that ghost afterwards has nothing authoritative to
        // snapshot — which is how undo ends up with a placeholder instead of the real subtree.
        DetachTreeNodesForRemovedDocuments(removedDocuments);
        RefreshTopMenuState();

        MarkCatalogEdited(isUndoRecorded: true);
        ReportDeleted(string.Join(", ", deletedNames), deletionIsNotUndoable);
        FocusBrowserRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ReportDeleted(string names, bool isNotUndoable, bool staleEntry = false)
    {
        if (isNotUndoable && !staleEntry)
        {
            StatusText = LocalizationService.Current.Format(TextKeys.DeletedNotUndoable, names);
        }
        else
        {
            ShowTransientStatus(LocalizationService.Current.Format(staleEntry ? TextKeys.DeletedStaleEntry : TextKeys.Deleted, names));
        }
    }

    private async Task DeleteSelectedTreeNodeAsync()
    {
        if (SelectedTreeNode is null || !CanDeleteTreeNode(SelectedTreeNode))
        {
            return;
        }

        var targetNode = SelectedTreeNode;

        var parentNode = FindParentTreeNode(TreeNodes, targetNode.Key);
        var siblings = parentNode?.Children ?? treeNodes;
        if (!siblings.Contains(targetNode))
        {
            return;
        }

        // Routed through the same helpers as browser deletion so both paths snapshot the complete subtree.
        // Only authoritative documents are snapshotted. A placeholder for a node whose record is already
        // gone would carry the default Type (File) and no ParentId, so undo would write back a record the
        // tree filters out of view and the browser cannot place — the user is told the delete was undone
        // while the tree shows nothing at all.
        IReadOnlyList<CatalogDocument> removedDocuments;
        if (catalogRepository is not null)
        {
            StartOperation(LocalizationService.Current.Get(TextKeys.Deleting));
            removedDocuments = await Task.Run<IReadOnlyList<CatalogDocument>>(() =>
            {
                var target = catalogRepository.Get(targetNode.Key);
                return target is null
                    ? []
                    : DeleteCatalogEntriesFromRepository([target], new DeletionProgressReporter(this));
            }).ConfigureAwait(true);
            ForgetRemovedCatalogEntries(removedDocuments);
        }
        else if (inMemoryCatalogEntries is not null)
        {
            var target = inMemoryCatalogEntries.FirstOrDefault(entry =>
                string.Equals(entry.Id, targetNode.Key, StringComparison.Ordinal));
            removedDocuments = target is null
                ? []
                : await DeleteCatalogEntriesFromInMemoryAsync([target]).ConfigureAwait(true);
        }
        else
        {
            removedDocuments = [];
        }

        EndDeleteProgress();

        // Nothing removed means the node was a stale artifact: detaching it is the whole operation. Leaving
        // it out of history matters, because an empty snapshot records no action and Ctrl+Z would then
        // quietly replay some earlier, unrelated operation.
        var nodeHadNoRecord = removedDocuments.Count == 0;
        var deletionIsNotUndoable = nodeHadNoRecord ||
                                    (undoManager is not null && !undoManager.RecordDeletion(removedDocuments));
        UpdateUndoRedoState();

        DetachTreeNode(parentNode, targetNode);

        if (!nodeHadNoRecord)
        {
            MarkCatalogEdited(isUndoRecorded: true);
        }

        ReportDeleted(targetNode.Title, deletionIsNotUndoable, nodeHadNoRecord);
        FocusTreeRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Detaches <paramref name="deletedNode"/> from the live tree and moves the selection to the
    /// sibling that took its place, mirroring list view deletion. Only the deleted subtree is
    /// touched, so sibling TreeViewItems stay realized and can receive keyboard focus.
    /// </summary>
    private void DetachTreeNode(BrowserTreeNode? parentNode, BrowserTreeNode deletedNode)
    {
        foreach (var descendant in FlattenNodes([deletedNode]))
        {
            treeNodesByKey.Remove(descendant.Key);
        }

        var siblings = parentNode?.Children ?? treeNodes;
        var deletedIndex = siblings.IndexOf(deletedNode);
        siblings.RemoveAt(deletedIndex);

        SelectedTreeNode = siblings.Count == 0
            ? parentNode
            : siblings[Math.Min(deletedIndex, siblings.Count - 1)];
    }

    /// <summary>
    /// Detaches every tree node whose record was removed through the browser pane.
    /// </summary>
    /// <remarks>
    /// In place, like <see cref="DetachTreeNode"/>, rather than by rebuilding: a rebuild destroys every
    /// realized TreeViewItem including the one holding keyboard focus. Only ids that are actually tree
    /// nodes are considered, so deleting plain files costs a dictionary lookup each and no tree walk.
    /// </remarks>
    private void DetachTreeNodesForRemovedDocuments(IReadOnlyList<CatalogDocument> removedDocuments)
    {
        var ids = removedDocuments
            .Select(static document => document.Id)
            .Where(id => !string.IsNullOrWhiteSpace(id) && treeNodesByKey.ContainsKey(id))
            .ToHashSet(StringComparer.Ordinal);

        if (ids.Count == 0)
        {
            return;
        }

        foreach (var id in ids)
        {
            treeNodesByKey.Remove(id);
        }

        DetachMatchingTreeNodes(treeNodes, ids);

        // The browser pane deletes children of the selected node, so the selection normally survives. When
        // it does not, keeping a detached node selected would leave the browser bound to a record that is
        // gone.
        if (SelectedTreeNode is not null && ids.Contains(SelectedTreeNode.Key))
        {
            SelectedTreeNode = FindParentTreeNode(TreeNodes, SelectedTreeNode.Key) ?? TreeNodes.FirstOrDefault();
        }
    }

    private static void DetachMatchingTreeNodes(IList<BrowserTreeNode> nodes, IReadOnlySet<string> ids)
    {
        for (var i = nodes.Count - 1; i >= 0; i--)
        {
            var node = nodes[i];

            // Children first, so each removal reaches the TreeView as a targeted notification against a
            // parent that is still attached.
            DetachMatchingTreeNodes(node.Children, ids);

            if (ids.Contains(node.Key))
            {
                nodes.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// In-memory counterpart of <see cref="DeleteCatalogEntriesFromRepository"/>: expands to the full subtree
    /// and returns what was removed, so the caller records a snapshot undo can actually restore.
    /// </summary>
    private async Task<IReadOnlyList<CatalogDocument>> DeleteCatalogEntriesFromInMemoryAsync(
        IReadOnlyList<CatalogDocument> items)
    {
        if (inMemoryCatalogEntries is null || items.Count == 0)
        {
            return [];
        }

        // The subtree walk reads the list the browser is bound to, so it runs over a copy and the removal is
        // applied back on the UI thread afterwards.
        var entries = inMemoryCatalogEntries.ToArray();
        var toDelete = await Task.Run(() => ExpandInMemoryDeletion(entries, items)).ConfigureAwait(true);

        var removed = inMemoryCatalogEntries
            .Where(entry => toDelete.Contains(entry.Id))
            .ToList();

        inMemoryCatalogEntries.RemoveAll(entry => toDelete.Contains(entry.Id));

        // Removed entries shrink their former parents; the recount runs against the list as it is now, so
        // the ancestors are summed from what actually remains.
        CatalogSizeMaintenance.RecalculateAncestors(
            inMemoryCatalogEntries,
            removed.Select(static entry => entry.ParentId));

        foreach (var deletedId in toDelete)
        {
            ForgetDeletedCatalogEntry(deletedId);
        }

        return removed;
    }

    private static HashSet<string> ExpandInMemoryDeletion(IReadOnlyList<CatalogDocument> entries,
        IReadOnlyList<CatalogDocument> items)
    {
        var toDelete = new HashSet<string>(
            items.Select(static entry => entry.Id).Where(static id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.Ordinal);

        var added = true;
        while (added)
        {
            added = false;
            foreach (var entry in entries)
            {
                if (entry.ParentId is not null && toDelete.Contains(entry.ParentId) && toDelete.Add(entry.Id))
                {
                    added = true;
                }
            }
        }

        return toDelete;
    }

    private bool CanDeleteTreeNode(BrowserTreeNode? node)
    {
        if (node is null || string.IsNullOrWhiteSpace(node.Key))
        {
            return false;
        }

        if (string.Equals(node.Key, "library", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    public bool CanRenameTreeNode(BrowserTreeNode? node)
    {
        return node is not null && !string.IsNullOrWhiteSpace(node.Key);
    }

    public bool CanRenameItem(object? parameter = null)
    {
        return ResolveTargetPane(parameter) == ActivePane.Tree
            ? CanRenameTreeNode(SelectedTreeNode)
            : CanRenameBrowserItem(SelectedBrowserItem);
    }

    /// <summary>Inline rename is offered only when exactly one browser item is selected.</summary>
    public bool CanRenameBrowserItem(CatalogDocument? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Id))
        {
            return false;
        }

        var selected = GetSelectedBrowserItems();
        return selected.Count == 1 && string.Equals(selected[0].Id, item.Id, StringComparison.Ordinal);
    }

    [RelayCommand(CanExecute = nameof(CanRenameItem))]
    private void RenameItem(object? parameter = null)
    {
        if (!CanRenameItem(parameter))
        {
            return;
        }

        if (ResolveTargetPane(parameter) == ActivePane.Tree)
        {
            BeginRename(SelectedTreeNode!);
            return;
        }

        BeginBrowserItemRename(SelectedBrowserItem!);
    }

    /// <summary>
    /// Swaps the node's tree label for an inline editor. The label itself is not touched until the
    /// edit is confirmed, so cancelling leaves the displayed name exactly as it was.
    /// </summary>
    public void BeginRename(BrowserTreeNode node)
    {
        if (!CanRenameTreeNode(node))
        {
            return;
        }

        if (renamingNode is not null && !ReferenceEquals(renamingNode, node))
        {
            CancelRename(renamingNode, restoreFocus: false);
        }

        if (EditingBrowserItemId is not null)
        {
            CancelBrowserItemRename(restoreFocus: false);
        }

        renamingNode = node;
        node.RenameError = null;
        node.RenameText = node.Title;
        node.IsRenaming = true;
        SelectedTreeNode = node;
        RenameRequested?.Invoke(this, EventArgs.Empty);
    }

    public void CommitRename(BrowserTreeNode? node = null)
    {
        node ??= renamingNode;
        if (node is null || !node.IsRenaming)
        {
            return;
        }

        var previousName = node.Title;
        var renameText = node.RenameText ?? string.Empty;
        var newName = renameText.Trim();
        if (string.Equals(renameText, previousName, StringComparison.Ordinal) ||
            (newName.Length > 0 && string.Equals(newName, previousName, StringComparison.Ordinal)))
        {
            FinishRename(node);
            FocusTreeRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (newName.Length == 0)
        {
            node.RenameError = LocalizationService.Current.Get(TextKeys.CatalogNameRequired);
            StatusText = node.RenameError;
            return;
        }

        if (!TryPersistCatalogRename(node.Key, newName))
        {
            FinishRename(node);
            StatusText = LocalizationService.Current.Format(TextKeys.RenameStaleEntry, previousName);
            FocusTreeRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        node.Title = newName;
        FinishRename(node);
        RefreshBrowserItemsForSelection();
        MarkCatalogEdited(isUndoRecorded: true);
        ShowTransientStatus(LocalizationService.Current.Format(TextKeys.Renamed, newName));
        FocusTreeRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <param name="restoreFocus">
    /// False when the edit ended because the user moved focus elsewhere; pulling focus back to the
    /// tree in that case would fight the click that ended the edit.
    /// </param>
    public void CancelRename(BrowserTreeNode? node = null, bool restoreFocus = true)
    {
        node ??= renamingNode;
        if (node is null)
        {
            return;
        }

        FinishRename(node);
        if (restoreFocus)
        {
            FocusTreeRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void FinishRename(BrowserTreeNode node)
    {
        node.IsRenaming = false;
        node.RenameText = string.Empty;
        node.RenameError = null;
        if (ReferenceEquals(renamingNode, node))
        {
            renamingNode = null;
        }
    }

    private bool TryPersistCatalogRename(string entryId, string newName)
    {
        if (catalogRepository is not null)
        {
            var stored = catalogRepository.Get(entryId);
            if (stored is null)
            {
                return false;
            }

            RunCatalogEdit(LocalizationService.Current.Get(TextKeys.Rename), () =>
            {
                catalogRepository.Save(stored.Id, stored.WithName(newName));
                undoManager?.RecordRename(stored, stored.Name, newName);
            });
            UpdateUndoRedoState();
            return true;
        }

        if (inMemoryCatalogEntries is null)
        {
            return false;
        }

        var index = inMemoryCatalogEntries.FindIndex(entry =>
            string.Equals(entry.Id, entryId, StringComparison.Ordinal));
        if (index < 0)
        {
            return false;
        }

        inMemoryCatalogEntries[index] = inMemoryCatalogEntries[index].WithName(newName);
        return true;
    }

    // Browser list rename state: one item is edited at a time and the list templates swap that row's
    // label for an editor while EditingBrowserItemId matches the row.
    [ObservableProperty] private string? editingBrowserItemId;

    [ObservableProperty] private string browserItemRenameText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBrowserItemRenameError))]
    private string? browserItemRenameError;

    public bool HasBrowserItemRenameError => !string.IsNullOrEmpty(BrowserItemRenameError);

    /// <summary>
    /// Starts an inline edit over the given browser item's name. The displayed document is not touched
    /// until the edit is committed, so cancelling leaves the list and catalog exactly as they were.
    /// </summary>
    public void BeginBrowserItemRename(CatalogDocument item)
    {
        if (!CanRenameBrowserItem(item))
        {
            return;
        }

        if (renamingNode is not null)
        {
            CancelRename(renamingNode, restoreFocus: false);
        }

        EditingBrowserItemId = item.Id;
        BrowserItemRenameError = null;
        BrowserItemRenameText = item.Name;
        SelectedBrowserItem = item;
        RenameRequested?.Invoke(this, EventArgs.Empty);
    }

    public void CommitBrowserItemRename()
    {
        var item = FindEditingBrowserItem();
        if (item is null)
        {
            FinishBrowserItemRename();
            return;
        }

        var previousName = item.Name;
        var renameText = BrowserItemRenameText ?? string.Empty;
        var newName = renameText.Trim();
        if (string.Equals(renameText, previousName, StringComparison.Ordinal) ||
            (newName.Length > 0 && string.Equals(newName, previousName, StringComparison.Ordinal)))
        {
            FinishBrowserItemRename();
            FocusBrowserRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (newName.Length == 0)
        {
            BrowserItemRenameError = LocalizationService.Current.Get(TextKeys.CatalogNameRequired);
            StatusText = BrowserItemRenameError;
            return;
        }

        var renamedId = item.Id;
        if (!TryPersistBrowserItemRename(item, newName))
        {
            FinishBrowserItemRename();
            StatusText = LocalizationService.Current.Format(TextKeys.RenameStaleEntry, previousName);
            FocusBrowserRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        FinishBrowserItemRename();
        RefreshTreeNodes();
        RefreshBrowserItemsForSelection();
        SelectedBrowserItem = FindBrowserItemById(renamedId) ?? SelectedBrowserItem;
        MarkCatalogEdited(isUndoRecorded: true);
        ShowTransientStatus(LocalizationService.Current.Format(TextKeys.Renamed, newName));
        FocusBrowserRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <param name="restoreFocus">
    /// False when the edit ended because the user moved focus elsewhere; pulling focus back to the
    /// list in that case would fight the click that ended the edit.
    /// </param>
    public void CancelBrowserItemRename(bool restoreFocus = true)
    {
        if (EditingBrowserItemId is null)
        {
            return;
        }

        FinishBrowserItemRename();
        if (restoreFocus)
        {
            FocusBrowserRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void FinishBrowserItemRename()
    {
        EditingBrowserItemId = null;
        BrowserItemRenameText = string.Empty;
        BrowserItemRenameError = null;
    }

    private CatalogDocument? FindEditingBrowserItem()
    {
        if (EditingBrowserItemId is not { Length: > 0 } editingId)
        {
            return null;
        }

        return FindBrowserItemById(editingId);
    }

    private CatalogDocument? FindBrowserItemById(string itemId) =>
        BrowserItems.FirstOrDefault(item => string.Equals(item.Id, itemId, StringComparison.Ordinal));

    private bool TryPersistBrowserItemRename(CatalogDocument item, string newName)
    {
        if (catalogRepository is null)
        {
            return TryPersistCatalogRename(item.Id, newName);
        }

        if (TryPersistCatalogRename(item.Id, newName))
        {
            return true;
        }

        // Entries projected by a plugin are not stored in the catalog; stage the rename the same way
        // the Properties dialog does so the list shows it for the rest of the session.
        StageBrowserItemRename(SelectedTreeNode?.Key ?? "library", item.Name, newName);
        return true;
    }

    private void StageBrowserItemRename(string nodeKey, string currentName, string newName)
    {
        var originalName = ResolveOriginalBrowserItemName(nodeKey, currentName);
        if (!renamedBrowserItemNamesByNodeKey.TryGetValue(nodeKey, out var renamedItems))
        {
            renamedItems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            renamedBrowserItemNamesByNodeKey[nodeKey] = renamedItems;
        }

        renamedItems[originalName] = newName;
        MarkCatalogEdited(isUndoRecorded: false);
    }

    private static BrowserTreeNode? FindParentTreeNode(IEnumerable<BrowserTreeNode> nodes, string childKey)
    {
        foreach (var node in nodes)
        {
            if (node.Children.Any(child => string.Equals(child.Key, childKey, StringComparison.Ordinal)))
            {
                return node;
            }

            var foundInChild = FindParentTreeNode(node.Children, childKey);
            if (foundInChild is not null)
            {
                return foundInChild;
            }
        }

        return null;
    }

    private void RevealRestoredTreeNode()
    {
        var restoredNode = undoManager?.History.LastCompletedAction?.AffectedEntryIds
            .Select(id => treeNodesByKey.GetValueOrDefault(id))
            .FirstOrDefault(node => node is not null);
        if (restoredNode is null)
        {
            return;
        }

        var parent = FindParentTreeNode(TreeNodes, restoredNode.Key);
        while (parent is not null)
        {
            parent.IsExpanded = true;
            parent = FindParentTreeNode(TreeNodes, parent.Key);
        }

        SelectedTreeNode = restoredNode;
        FocusTreeRequested?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshTreeNodes(string? preferredSelectedKey = null)
    {
        lock (viewRefreshLock)
        {
            RefreshTreeNodesCore(preferredSelectedKey);
        }
    }

    private void RefreshTreeNodesCore(string? preferredSelectedKey)
    {
        var targetKey = preferredSelectedKey ?? SelectedTreeNode?.Key;
        var expandedKeys = FlattenNodes(TreeNodes)
            .Where(static node => node.IsExpanded)
            .Select(static node => node.Key)
            .ToHashSet(StringComparer.Ordinal);

        treeNodes.Clear();
        foreach (var node in GetTreeNodes()) treeNodes.Add(node);
        var allTreeNodes = FlattenNodes(treeNodes).ToArray();
        foreach (var node in allTreeNodes)
        {
            if (expandedKeys.Contains(node.Key))
            {
                node.IsExpanded = true;
            }
        }

        treeNodesByKey = allTreeNodes
            .GroupBy(static node => node.Key, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.Ordinal);
        OnPropertyChanged(nameof(TreeNodes));

        if (targetKey is not null && treeNodesByKey.TryGetValue(targetKey, out var matchedNode))
        {
            SelectedTreeNode = matchedNode;
        }
        else
        {
            SelectedTreeNode = TreeNodes.FirstOrDefault();
        }
    }

    [RelayCommand]
    private void OpenOptions()
    {
        ShowOptions(preselectCategoryId: null);
    }

    [RelayCommand]
    private void OpenDetailsColumnsOptions()
    {
        ShowOptions(OptionsDialogViewModel.DetailsColumnsCategoryId);
    }

    private void ShowOptions(string? preselectCategoryId, string? selectCollectionId = null)
    {
        if (OptionsRequested is null)
        {
            StatusText = LocalizationService.Current.Get(TextKeys.OptionsDialogIsNotImplementedYet);
            return;
        }

        OptionsRequested.Invoke(this, CreateOptionsRequest(preselectCategoryId, selectCollectionId));
    }

    public OptionsDialogRequestedEventArgs CreateOptionsRequest(string? preselectCategoryId, string? selectCollectionId = null)
    {
        var dialog = new OptionsDialogViewModel();
        if (CreateCollectionsViewModel() is { } collections)
        {
            dialog.SetCollections(collections);
            if (!string.IsNullOrWhiteSpace(selectCollectionId))
            {
                collections.SelectCollectionById(selectCollectionId);
            }
        }

        return new OptionsDialogRequestedEventArgs
        {
            Dialog = dialog,
            PreselectCategoryId = preselectCategoryId,
            Complete = (accepted, pluginPath, language) =>
            {
                if (!accepted)
                {
                    return;
                }

                ShowTransientStatus(LocalizationService.Current.Format(TextKeys.OptionsSavedLanguage, language));
            }
        };
    }

    [RelayCommand]
    private void ToggleDetailsColumn(string? columnId)
    {
        var definition = DetailsColumnsCatalog.Find(columnId);
        if (definition is null || definition.IsRequired)
        {
            return;
        }

        var setting = detailsColumnSettings.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, definition.Id, StringComparison.OrdinalIgnoreCase));
        if (setting is null)
        {
            return;
        }

        setting.IsVisible = !setting.IsVisible;
        OnPropertyChanged(nameof(BrowserDetailsColumns));
        RefreshDetailsHeaderMenuItems();
        DetailsColumnsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ApplyDetailsColumnSettings(IEnumerable<DetailsColumnSettingDocument>? settings)
    {
        detailsColumnSettings = DetailsColumnsCatalog.Normalize(settings);
        OnPropertyChanged(nameof(BrowserDetailsColumns));
        RefreshDetailsHeaderMenuItems();
    }

    /// <summary>
    /// Moves a visible column to a new position in the visible order. Returns <c>true</c> when the
    /// order actually changed, in which case <see cref="DetailsColumnsChanged"/> is raised so the host
    /// can persist the layout.
    /// </summary>
    public bool MoveDetailsColumn(string columnId, int targetVisibleIndex)
    {
        var updated = DetailsColumnsCatalog.MoveVisibleColumn(detailsColumnSettings, columnId, targetVisibleIndex);
        if (!SettingsDiffer(detailsColumnSettings, updated))
        {
            return false;
        }

        detailsColumnSettings = updated;
        OnPropertyChanged(nameof(BrowserDetailsColumns));
        RefreshDetailsHeaderMenuItems();
        DetailsColumnsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Stores a dragged column width. Returns <c>true</c> when the width actually changed, in which
    /// case <see cref="DetailsColumnsChanged"/> is raised so the host can persist the layout.
    /// </summary>
    public bool ResizeDetailsColumn(string columnId, double width)
    {
        var updated = DetailsColumnsCatalog.SetColumnWidth(detailsColumnSettings, columnId, width);
        if (!SettingsDiffer(detailsColumnSettings, updated))
        {
            return false;
        }

        detailsColumnSettings = updated;
        OnPropertyChanged(nameof(BrowserDetailsColumns));
        RefreshDetailsHeaderMenuItems();
        DetailsColumnsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public IReadOnlyList<DetailsColumnSettingDocument> GetDetailsColumnSettings()
    {
        return detailsColumnSettings
            .Select(static setting => new DetailsColumnSettingDocument
            {
                Id = setting.Id,
                IsVisible = setting.IsVisible,
                Width = setting.Width
            })
            .ToArray();
    }

    private static bool SettingsDiffer(
        IReadOnlyList<DetailsColumnSettingDocument> current,
        IReadOnlyList<DetailsColumnSettingDocument> updated)
    {
        if (current.Count != updated.Count)
        {
            return true;
        }

        for (var i = 0; i < current.Count; i++)
        {
            if (!string.Equals(current[i].Id, updated[i].Id, StringComparison.OrdinalIgnoreCase) ||
                current[i].IsVisible != updated[i].IsVisible ||
                current[i].Width != updated[i].Width)
            {
                return true;
            }
        }

        return false;
    }

    public const string ProjectWebsiteUrl = "https://sourceforge.net/projects/skycd/";

    public const string ProjectAreaUrl = "https://github.com/SkyCD/SkyCD";

    /// <summary>Launches an external link through the shared validated path; replaceable in tests.</summary>
    public Func<string?, Action<ProcessStartInfo>, bool> ExternalLinkOpener { get; set; } =
        ExternalLinkLauncher.TryOpen;

    /// <summary>Receives external-link failure details for the app log; wired by the host view.</summary>
    public Action<string>? ExternalLinkFailureLog { get; set; }

    [RelayCommand]
    private void OpenProjectWebsite()
    {
        OpenExternalLink(
            ProjectWebsiteUrl,
            TextKeys.OpeningSourceForgeProjectWebsite,
            TextKeys.FailedToOpenSourceForgeWebsite);
    }

    [RelayCommand]
    private void OpenGithubArea()
    {
        OpenExternalLink(
            ProjectAreaUrl,
            TextKeys.OpeningGitHubProjectArea,
            TextKeys.FailedToOpenGitHubArea);
    }

    private void OpenExternalLink(string url, string openingKey, string failureKey)
    {
        bool opened;
        try
        {
            opened = ExternalLinkOpener(url, static startInfo =>
            {
                using var process = Process.Start(startInfo);
            });
        }
        catch (Exception ex)
        {
            opened = false;
            ExternalLinkFailureLog?.Invoke($"External link launcher threw for {url}: {ex.Message}");
        }

        if (opened)
        {
            ShowTransientStatus(LocalizationService.Current.Get(openingKey));
            return;
        }

        ExternalLinkFailureLog?.Invoke($"Failed to open external link {url}.");
        StatusText = LocalizationService.Current.Format(failureKey, url);
    }

    [RelayCommand]
    private void OpenAbout()
    {
        if (AboutRequested is null)
        {
            StatusText = LocalizationService.Current.Get(TextKeys.AboutDialogIsNotImplementedYet);
            return;
        }

        AboutRequested.Invoke(this, EventArgs.Empty);
        StatusText = DefaultStatusText;
    }

    [RelayCommand(CanExecute = nameof(CanExpandSelection))]
    private void ExpandSelection(string? context)
    {
        if (!TryResolveContextNode(context, out var targetNode))
        {
            return;
        }

        targetNode.IsExpanded = true;
        SelectedTreeNode = targetNode;
        ShowTransientStatus(LocalizationService.Current.Format(TextKeys.Expanded, targetNode.Title));
    }

    [RelayCommand(CanExecute = nameof(CanCollapseSelection))]
    private void CollapseSelection(string? context)
    {
        if (!TryResolveContextNode(context, out var targetNode))
        {
            return;
        }

        targetNode.IsExpanded = false;
        SelectedTreeNode = targetNode;
        ShowTransientStatus(LocalizationService.Current.Format(TextKeys.Collapsed, targetNode.Title));
    }

    [RelayCommand]
    private void SetViewMode(string modeKey)
    {
        if (Enum.TryParse<BrowserViewMode>(modeKey, true, out var mode))
        {
            CurrentViewMode = mode;
            ShowTransientStatus(LocalizationService.Current.Format(TextKeys.ViewMode, GetViewModeDisplayName(mode)));
        }
    }

    [RelayCommand]
    private void SetSortMode(string sortKey)
    {
        var selected = GetSelectedBrowserItems();
        var mode = NormalizeSortMode(sortKey);
        var columnChanged = !IsSortMode(mode);
        CurrentSortMode = mode;
        if (columnChanged)
        {
            IsSortDescending = false;
        }

        RefreshBrowserItemsForSelection(selectionToRestore: selected);
        ShowTransientStatus(LocalizationService.Current.Format(TextKeys.ArrangeIconsBy, GetSortColumnLabel(mode)));
    }

    /// <summary>
    /// Sorts by the clicked details column: a click on the active column flips the direction, while a
    /// different column starts ascending.
    /// </summary>
    [RelayCommand]
    private void SortByColumn(string? columnId)
    {
        var selected = GetSelectedBrowserItems();
        var mode = NormalizeSortMode(columnId);
        if (IsSortMode(mode))
        {
            IsSortDescending = !IsSortDescending;
        }
        else
        {
            CurrentSortMode = mode;
            IsSortDescending = false;
        }

        RefreshBrowserItemsForSelection(selectionToRestore: selected);
        ShowTransientStatus(LocalizationService.Current.Format(TextKeys.ArrangeIconsBy, GetSortColumnLabel(mode)));
    }

    [RelayCommand]
    private void ToggleStatusBar()
    {
        IsStatusBarVisible = !IsStatusBarVisible;
    }

    [RelayCommand]
    private void Refresh()
    {
        StartOperation(LocalizationService.Current.Get(TextKeys.UpdatingView));
        SetProgress(60, LocalizationService.Current.Get(TextKeys.ParsingCatalog));

        // The tree is built from the repository, so anything that changed underneath it — a restore, an
        // import, an edit made while the pane was stale — only becomes visible once it is rebuilt. Without
        // this the command refreshed the browser but left the tree showing whatever it held.
        RefreshTreeNodes();
        RefreshBrowserItemsForSelection();
        InvalidatePreviewImageCache();

        // Deferred from history eviction: reclaiming inline with the eviction would run a cache scan on the
        // UI thread in the middle of a deletion, so it waits for a point the user already expects work.
        if (previewArtifactReclaimPending)
        {
            previewArtifactReclaimPending = false;
            ReclaimUnreferencedPreviewArtifacts();
        }

        CompleteOperation();
    }

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private void Copy(object? parameter)
    {
        if (GetCopyTarget(parameter) is not { } target)
        {
            return;
        }

        ClipboardItem = target;
        ShowTransientStatus(LocalizationService.Current.Format(TextKeys.Copied, target.Name));
    }

    private bool CanCopy(object? parameter) => GetCopyTarget(parameter) is not null;

    private CatalogDocument? GetCopyTarget(object? parameter) =>
        parameter is not null && ResolveTargetPane(parameter) == ActivePane.Tree
            ? GetSelectedTreeDocument()
            : SelectedBrowserItem;

    [RelayCommand(CanExecute = nameof(IsPasteEnabled))]
    private void Paste()
    {
        if (ClipboardItem is null)
        {
            return;
        }

        StatusText = LocalizationService.Current.Get(TextKeys.PasteUnavailable);
    }

    [RelayCommand(CanExecute = nameof(CanNavigateToFolder))]
    private void NavigateToFolder()
    {
        if (TryResolveNodeFromBrowserSelection(out var targetNode))
        {
            SelectedTreeNode = targetNode;
            ShowTransientStatus(LocalizationService.Current.Format(TextKeys.NavigatedTo, targetNode.Title));
        }
    }

    private bool CanNavigateToFolder()
    {
        return TryResolveNodeFromBrowserSelection(out _);
    }

    [RelayCommand(CanExecute = nameof(CanNavigateToParentFolder))]
    private void NavigateToParentFolder()
    {
        if (SelectedTreeNode is null)
        {
            return;
        }

        var parentNode = FindParentTreeNode(TreeNodes, SelectedTreeNode.Key);
        if (parentNode is not null)
        {
            SelectedTreeNode = parentNode;
            ShowTransientStatus(LocalizationService.Current.Format(TextKeys.NavigatedTo, parentNode.Title));
        }
    }

    private bool CanNavigateToParentFolder()
    {
        return SelectedTreeNode is not null && FindParentTreeNode(TreeNodes, SelectedTreeNode.Key) is not null;
    }

    [RelayCommand(CanExecute = nameof(IsCutEnabled))]
    private void Cut()
    {
        if (SelectedBrowserItem is null)
        {
            return;
        }

        ClipboardItem = SelectedBrowserItem;
        ShowTransientStatus(LocalizationService.Current.Format(TextKeys.Cut, SelectedBrowserItem.Name));
    }

    [RelayCommand(CanExecute = nameof(IsDeleteEnabled))]
    private void ApplyBrowserItemStatus(string? statusName)
    {
        var targets = GetSelectedBrowserItems();
        if (targets.Count == 0)
        {
            return;
        }

        var status = statusVariants.FirstOrDefault(variant =>
            string.Equals(variant.Name, statusName, StringComparison.OrdinalIgnoreCase));

        // Record old statuses for undo
        var oldStatuses = targets.ToDictionary(t => t, t => (t.Status, t.UnresolvedAscdStatus));
        var oldProperties = targets.ToDictionary(t => t.Id, t => new PropertiesCollection(t.Properties));
        RunCatalogEdit(LocalizationService.Current.Get(TextKeys.Status), () =>
        {

            if (status is null)
            {
                foreach (var target in targets)
                {
                    ApplyStatusMetadata(target, null);
                    target.UnresolvedAscdStatus = null;
                }

                ShowTransientStatus(targets.Count == 1
                    ? LocalizationService.Current.Format(TextKeys.ClearedStatusFor, targets[0].Name)
                    : LocalizationService.Current.Format(TextKeys.ClearedStatusForItems, targets.Count));
            }
            else
            {
                var applicableTargets = targets
                    .Where(target => IsStatusApplicableToItem(status, target))
                    .ToArray();
                foreach (var target in applicableTargets)
                {
                    ApplyStatusMetadata(target, status);
                    target.UnresolvedAscdStatus = null;
                }

                if (applicableTargets.Length == 0)
                {
                    StatusText = LocalizationService.Current.Format(TextKeys.StatusIsNotSupportedForSelectedItemTypes, status.Name);
                }
                else
                {
                    ShowTransientStatus(applicableTargets.Length == 1
                        ? LocalizationService.Current.Format(TextKeys.StatusAppliedTo, status.Name, applicableTargets[0].Name)
                        : LocalizationService.Current.Format(TextKeys.StatusAppliedToItems, status.Name, applicableTargets.Length));
                }

                // Record status changes for undo
                foreach (var target in applicableTargets)
                {
                    if (oldStatuses.TryGetValue(target, out var oldStatus))
                    {
                        undoManager?.RecordStatusChange(target, oldStatus.Status, status.Name, oldStatus.UnresolvedAscdStatus);
                    }
                }
            }

            // Record status clears for undo
            if (status is null)
            {
                foreach (var target in targets)
                {
                    if (oldStatuses.TryGetValue(target, out var oldStatus))
                    {
                        undoManager?.RecordStatusChange(target, oldStatus.Status, null, oldStatus.UnresolvedAscdStatus);
                    }
                }
            }

            // Save changes to repository
            if (catalogRepository is not null)
            {
                foreach (var target in targets)
                {
                    catalogRepository.Save(target.Id, target);
                    undoManager?.RecordPropertyChanges(target, oldProperties[target.Id]);
                }
            }

        });
        UpdateUndoRedoState();
        MarkCatalogEdited(isUndoRecorded: true);
        RefreshBrowserItemsForSelection();
    }

    private bool IsTaggingEnabled() =>
        tagService is not null && GetSelectedBrowserItems().Count > 0;

    /// <summary>
    /// Tri-state bulk tag toggle: when every selected entry already carries the
    /// tag it is removed from all of them, otherwise it is added to the entries
    /// missing it. Unrelated tags are never touched.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsTaggingEnabled))]
    private void ToggleTagForEntries(string? tagId)
    {
        var targets = GetSelectedBrowserItems();
        if (tagService is null || targets.Count == 0 || string.IsNullOrWhiteSpace(tagId))
        {
            return;
        }

        var tagName = tagService.GetTags()
            .FirstOrDefault(tag => string.Equals(tag.Id, tagId, StringComparison.Ordinal))?.Name ?? tagId;
        var oldById = targets.ToDictionary(
            target => target.Id,
            target => (IReadOnlyList<string>)tagService.GetEntryTagIds(target.Id));
        var allAssigned = oldById.Values.All(ids => ids.Contains(tagId, StringComparer.Ordinal));
        var changes = new Dictionary<string, (IReadOnlyList<string> OldTagIds, IReadOnlyList<string> NewTagIds)>(StringComparer.Ordinal);
        var affectedCount = 0;

        foreach (var target in targets)
        {
            var oldIds = oldById[target.Id];
            IReadOnlyList<string> newIds = allAssigned
                ? oldIds.Where(id => !string.Equals(id, tagId, StringComparison.Ordinal)).ToArray()
                : oldIds.Contains(tagId, StringComparer.Ordinal)
                    ? oldIds
                    : [.. oldIds, tagId];
            if (!oldIds.SequenceEqual(newIds, StringComparer.Ordinal))
            {
                tagService.SetEntryTags(target.Id, newIds);
                changes[target.Id] = (oldIds, newIds);
                affectedCount++;
            }
        }

        if (changes.Count > 0)
        {
            undoManager?.RecordTagsBatchChange(changes);
        }

        ShowTransientStatus(allAssigned
            ? LocalizationService.Current.Format(TextKeys.TagRemovedFromItems, tagName, affectedCount)
            : LocalizationService.Current.Format(TextKeys.TagAddedToItems, tagName, affectedCount));

        UpdateUndoRedoState();
        MarkCatalogEdited(isUndoRecorded: true);
        RefreshTagsMenuItems();
        RefreshBrowserItemsForSelection(selectionToRestore: targets);
    }

    private (int Assigned, int Total) GetTagAssignmentCounts(string tagId)
    {
        var targets = GetSelectedBrowserItems();
        if (tagService is null || targets.Count == 0)
        {
            return (0, 0);
        }

        var assigned = targets.Count(target =>
            tagService.GetEntryTagIds(target.Id).Contains(tagId, StringComparer.Ordinal));
        return (assigned, targets.Count);
    }

    [RelayCommand]
    private void OpenTagsDialog()
    {
        if (tagService is null || tagRepository is null || catalogRepository is null)
        {
            return;
        }

        var dialog = new TagsDialogViewModel(
            tagService,
            undoManager,
            catalogRepository,
            tagRepository,
            onChanged: () =>
            {
                MarkCatalogEdited(isUndoRecorded: true);
                UpdateUndoRedoState();
                RefreshTagsMenuItems();
                RefreshBrowserItemsForSelection();
            },
            navigate: NavigateToDocument);
        TagsRequested?.Invoke(this, new TagsDialogRequestedEventArgs { Dialog = dialog });
    }

    private void NavigateToDocument(CatalogDocument document)
    {
        NavigateToFindResult(new CatalogFindResult(document, string.Empty, string.Empty));
    }

    public void ApplySessionState(BrowserViewMode viewMode, string? sortMode, bool isStatusBarVisible, bool isSortDescending = false)
    {
        CurrentViewMode = viewMode;
        IsSortDescending = isSortDescending;
        CurrentSortMode = NormalizeSortMode(sortMode);
        IsStatusBarVisible = isStatusBarVisible;
        RefreshBrowserItemsForSelection();
    }

    public void SetStatusVariants(IEnumerable<StatusVariantDocument>? variants)
    {
        statusVariants.Clear();
        foreach (var variant in (variants ?? [])
                     .Where(static variant => !string.IsNullOrWhiteSpace(variant.Name))
                     .Select(static variant => new StatusVariantDocument
                     {
                         Name = variant.Name.Trim(),
                         IconGlyph = variant.IconGlyph.Trim(),
                         IconColor = string.IsNullOrWhiteSpace(variant.IconColor) ? "#FFFFFF" : variant.IconColor.Trim(),
                         ItemTypes = variant.ItemTypes
                     }))
        {
            statusVariants.Add(variant);
        }

        RefreshTopMenuState();
    }

    private static string GetViewModeDisplayName(BrowserViewMode viewMode)
    {
        return viewMode switch
        {
            BrowserViewMode.SmallIcons => LocalizationService.Current.Get(TextKeys.SmallIcons),
            BrowserViewMode.LargeIcons => LocalizationService.Current.Get(TextKeys.LargeIcons),
            BrowserViewMode.Tiles => LocalizationService.Current.Get(TextKeys.Tiles2),
            BrowserViewMode.List => LocalizationService.Current.Get(TextKeys.List2),
            BrowserViewMode.Details => LocalizationService.Current.Get(TextKeys.Details2),
            _ => viewMode.ToString()
        };
    }

    private static IEnumerable<BrowserTreeNode> FlattenNodes(IEnumerable<BrowserTreeNode> roots)
    {
        foreach (var root in roots)
        {
            yield return root;
            foreach (var child in FlattenNodes(root.Children))
            {
                yield return child;
            }
        }
    }

    private bool CanExpandSelection(string? context)
    {
        return TryResolveContextNode(context, out _);
    }

    private bool CanCollapseSelection(string? context)
    {
        return TryResolveContextNode(context, out _);
    }

    private bool TryResolveContextNode(string? context, [NotNullWhen(true)] out BrowserTreeNode? targetNode)
    {
        if (string.Equals(context, "list", StringComparison.OrdinalIgnoreCase) &&
            TryResolveNodeFromBrowserSelection(out targetNode))
        {
            return true;
        }

        if (SelectedTreeNode is not null)
        {
            targetNode = SelectedTreeNode;
            return true;
        }

        return TryResolveNodeFromBrowserSelection(out targetNode);
    }

    private bool TryResolveNodeFromBrowserSelection([NotNullWhen(true)] out BrowserTreeNode? targetNode)
    {
        if (SelectedBrowserItem is not null && treeNodesByKey.TryGetValue(SelectedBrowserItem.Id, out targetNode))
        {
            return true;
        }

        targetNode = null;
        return false;
    }

    private bool TryBuildPropertiesDialog(
        [NotNullWhen(true)] out PropertiesDialogViewModel? dialog,
        string? initialDetailsTabKey = null)
    {
        if (ActivePane == ActivePane.Tree && SelectedTreeNode is not null)
        {
            var objectKey = GetTreeNodeObjectKey(SelectedTreeNode);
            var comments = GetObjectComments(objectKey, SelectedTreeNode.Key);
            var document = FindCatalogDocument(SelectedTreeNode.Key);

            dialog = new PropertiesDialogViewModel(
                objectKey,
                SelectedTreeNode.Title,
                SelectedTreeNode.IconGlyph,
                comments,
                GetBrowserItemInfoProperties(SelectedTreeNode.Key),
                propertyValueLocalizer,
                document?.Size,
                document?.HasKnownSize ?? false);
            AttachDetailsTabs(dialog, initialDetailsTabKey);
            return true;
        }

        if (SelectedBrowserItem is not null)
        {
            var objectKey = GetBrowserItemObjectKey(SelectedBrowserItem);
            var comments = GetObjectComments(objectKey, SelectedBrowserItem.Id);
            var infoProperties = GetBrowserItemInfoProperties(SelectedBrowserItem.Id);
            var document = FindCatalogDocument(SelectedBrowserItem.Id);

            dialog = new PropertiesDialogViewModel(
                objectKey,
                SelectedBrowserItem.Name,
                SelectedBrowserItem.IconGlyph,
                comments,
                infoProperties,
                propertyValueLocalizer,
                document?.Size,
                document?.HasKnownSize ?? false);
            if (tagService is not null)
            {
                dialog.InitializeTags(
                    tagService.GetTags().Select(tag => (tag.Id, tag.Name)),
                    tagService.GetEntryTagIds(SelectedBrowserItem.Id));
            }

            if (aiDescriptionService is not null)
            {
                dialog.InitializeDescription(aiDescriptionService, SelectedBrowserItem.Id);
            }

            AttachDetailsTabs(dialog, initialDetailsTabKey);
            return true;
        }

        if (SelectedTreeNode is not null)
        {
            var objectKey = GetTreeNodeObjectKey(SelectedTreeNode);
            var comments = GetObjectComments(objectKey, SelectedTreeNode.Key);
            var document = FindCatalogDocument(SelectedTreeNode.Key);

            dialog = new PropertiesDialogViewModel(
                objectKey,
                SelectedTreeNode.Title,
                SelectedTreeNode.IconGlyph,
                comments,
                GetBrowserItemInfoProperties(SelectedTreeNode.Key),
                propertyValueLocalizer,
                document?.Size,
                document?.HasKnownSize ?? false);
            AttachDetailsTabs(dialog, initialDetailsTabKey);
            return true;
        }

        dialog = null;
        return false;
    }

    /// <summary>
    /// Attaches the tabs contributed by enabled feature plugins for the selected entry and records which
    /// tab the dialog should select. Non-entry selections get no plugin tabs.
    /// </summary>
    private void AttachDetailsTabs(PropertiesDialogViewModel dialog, string? initialDetailsTabKey)
    {
        dialog.InitialDetailsTabKey = initialDetailsTabKey;
        if (catalogFeatures is null || GetSelectedCatalogEntry() is not { } entry)
        {
            return;
        }

        dialog.InitializeDetailsTabs(catalogFeatures.GetEntryDetailsTabs(entry));
    }

    private string GetObjectComments(string objectKey, string documentId)
    {
        if (FindCatalogDocument(documentId) is { } document)
        {
            return document.Properties.TryGetValue("Comment", out var comment) ? comment?.ToString() ?? string.Empty : string.Empty;
        }
        return commentsByObjectKey.TryGetValue(objectKey, out var comments)
            ? comments
            : string.Empty;
    }

    private string GetBrowserItemObjectKey(CatalogDocument item)
    {
        var nodeKey = SelectedTreeNode?.Key ?? "library";
        var originalName = ResolveOriginalBrowserItemName(nodeKey, item.Name);
        return $"item:{nodeKey}:{originalName}";
    }

    private static string GetTreeNodeObjectKey(BrowserTreeNode node)
    {
        return $"tree:{node.Key}";
    }

    private static string GetDisplayFileName(string filePath)
    {
        var normalizedPath = filePath.Replace('\\', '/');
        var fileName = Path.GetFileName(normalizedPath);
        return string.IsNullOrWhiteSpace(fileName) ? filePath : fileName;
    }

    private void RefreshBrowserItemsForSelection(bool preserveViewport = false,
        IReadOnlyList<CatalogDocument>? selectionToRestore = null)
    {
        lock (viewRefreshLock)
        {
            RefreshBrowserItemsForSelectionCore(preserveViewport, selectionToRestore);
        }
    }

    private void RefreshBrowserItemsForSelectionCore(bool preserveViewport,
        IReadOnlyList<CatalogDocument>? selectionToRestore)
    {
        var previouslySelectedName = SelectedBrowserItem?.Name;
        var nodeKey = SelectedTreeNode?.Key ?? "library";
        var baseItems = GetBrowserItems(nodeKey);
        if (deletedItemNamesByNodeKey.TryGetValue(nodeKey, out var deletedNames) && deletedNames.Count > 0)
        {
            baseItems = baseItems
                .Where(item => !deletedNames.Contains(item.Name))
                .ToArray();
        }

        var addedItems = addedItemsByNodeKey.TryGetValue(nodeKey, out var runtimeItems)
            ? runtimeItems
            : [];
        var items = baseItems.Concat(addedItems).ToArray();
        if (deletedItemNamesByNodeKey.TryGetValue(nodeKey, out deletedNames) && deletedNames.Count > 0)
        {
            items = items.Where(item => !deletedNames.Contains(item.Name)).ToArray();
        }

        if (renamedBrowserItemNamesByNodeKey.TryGetValue(nodeKey, out var renamedItems) && renamedItems.Count > 0)
        {
            items = items
                .Select(item =>
                {
                    if (!renamedItems.TryGetValue(item.Name, out var renamedName))
                    {
                        return item;
                    }

                    return new CatalogDocument
                    {
                        Id = item.Id,
                        Name = renamedName,
                        ParentId = item.ParentId,
                        Type = item.Type,
                        Size = item.Size,
                        ChildrenCount = item.ChildrenCount,
                        ContentsState = item.ContentsState,
                        Status = item.Status,
                        Properties = item.Properties
                    };
                })
                .ToArray();
        }

        items = ApplyCatalogDecorations(items).ToArray();
        ApplyPreferredNames(items);

        if (items.Length == 0)
        {
            BrowserItems = [];
            SelectedBrowserItem = null;
            SelectedBrowserItems = new List<CatalogDocument>();
            UpdateSelectedContentsNotice();
            RefreshQuickFind();
            return;
        }

        var refreshedItems = BrowserItemSorting.Sort(items, CurrentSortMode, IsSortDescending);

        if (preserveViewport && BrowserItems.Count <= refreshedItems.Length &&
            BrowserItems.Select(item => item.Id).SequenceEqual(refreshedItems.Take(BrowserItems.Count).Select(item => item.Id)))
        {
            for (var index = 0; index < BrowserItems.Count; index++)
            {
                var previous = BrowserItems[index];
                var updated = refreshedItems[index];
                if (previous.Size != updated.Size || previous.ChildrenCount != updated.ChildrenCount ||
                    !previous.Properties.SequenceEqual(updated.Properties))
                {
                    BrowserItems[index] = updated;
                    if (SelectedBrowserItem?.Id == updated.Id)
                    {
                        SelectedBrowserItem = updated;
                    }
                }
            }

            foreach (var item in refreshedItems.Skip(BrowserItems.Count))
            {
                BrowserItems.Add(item);
            }

            UpdateSelectedContentsNotice();
            RefreshQuickFind();
            return;
        }

        // Replace the collection in one notification; per-item Add raises one collection change and one
        // layout pass per file, which is what made a large folder stall the window.
        BrowserItems = new ObservableCollection<CatalogDocument>(refreshedItems);
        if (selectionToRestore is null)
        {
            SelectedBrowserItem = refreshedItems.FirstOrDefault(item =>
                item.Name.Equals(previouslySelectedName, StringComparison.OrdinalIgnoreCase)) ?? refreshedItems[0];
            SelectedBrowserItems = SelectedBrowserItem is { } selected ? new List<CatalogDocument> { selected } : [];
            UpdateSelectedContentsNotice();
            RefreshQuickFind();
            return;
        }

        // Update the visible rows before restoring their selection, including when quick find is active.
        RefreshQuickFind(refreshCurrentFolderImmediately: true);
        var visibleItems = VisibleBrowserItems;
        var restoredSelection = new List<CatalogDocument>();
        if (visibleItems.Count > 0)
        {
            var refreshedById = visibleItems.ToLookup(item => item.Id, StringComparer.Ordinal);
            foreach (var oldItem in selectionToRestore)
            {
                if (refreshedById[oldItem.Id].FirstOrDefault() is { } refreshedItem)
                {
                    restoredSelection.Add(refreshedItem);
                }
            }
        }

        SelectedBrowserItems = restoredSelection;
        UpdateSelectedContentsNotice();
    }

    private void UpdateSelectedContentsNotice()
    {
        var document = SelectedTreeNode is null ? null : FindCatalogDocument(SelectedTreeNode.Key);
        var notice = document?.ContentsState == CatalogContentsState.NotScanned
            ? LocalizationService.Current.Get(TextKeys.ContentsNotScanned)
            : null;
        SelectedContentsNotice = notice;
        ShowContentsNotScannedNotice = !string.IsNullOrWhiteSpace(notice) && BrowserItems.Count == 0;
    }

    private CatalogDocument? FindCatalogDocument(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return null;
        }

        if (catalogRepository is not null)
        {
            return catalogRepository.Get(itemId);
        }

        return (inMemoryCatalogEntries ?? [])
            .FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.Ordinal));
    }

    private bool ApplyBrowserItemRenameIfNeeded(PropertiesDialogViewModel dialog, string? selectedId)
    {
        var requestedName = dialog.Name.Trim();
        if (selectedId is not null && catalogRepository?.Get(selectedId) is { } stored)
        {
            if (requestedName.Length == 0 || requestedName == stored.Name)
            {
                return false;
            }
            catalogRepository.Save(stored.Id, new CatalogDocument
            {
                Id = stored.Id,
                Name = requestedName,
                ParentId = stored.ParentId,
                Type = stored.Type,
                Size = stored.Size,
                ChildrenCount = stored.ChildrenCount,
                ContentsState = stored.ContentsState,
                Status = stored.Status,
                Properties = new PropertiesCollection(stored.Properties)
            });
            undoManager?.RecordRename(stored, stored.Name, requestedName);
            RefreshTreeNodes();
            RefreshBrowserItemsForSelection();
            SelectedBrowserItem = BrowserItems.FirstOrDefault(item => item.Id == stored.Id);
            return true;
        }
        if (SelectedBrowserItem is null || SelectedTreeNode is null)
        {
            return false;
        }

        var nodeKey = SelectedTreeNode.Key;
        var currentDisplayName = SelectedBrowserItem.Name;
        if (string.IsNullOrWhiteSpace(requestedName) ||
            requestedName.Equals(currentDisplayName, StringComparison.Ordinal))
        {
            return false;
        }

        StageBrowserItemRename(nodeKey, currentDisplayName, requestedName);
        RefreshBrowserItemsForSelection();
        SelectedBrowserItem = BrowserItems.FirstOrDefault(item =>
            item.Name.Equals(requestedName, StringComparison.OrdinalIgnoreCase));
        return true;
    }

    private string ResolveOriginalBrowserItemName(string nodeKey, string displayName)
    {
        if (!renamedBrowserItemNamesByNodeKey.TryGetValue(nodeKey, out var renamedItems))
        {
            return displayName;
        }

        foreach (var (original, renamed) in renamedItems)
        {
            if (renamed.Equals(displayName, StringComparison.OrdinalIgnoreCase))
            {
                return original;
            }
        }

        return displayName;
    }

    partial void OnSelectedTreeNodeChanged(BrowserTreeNode? oldValue, BrowserTreeNode? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.Children.CollectionChanged -= OnSelectedTreeChildrenChanged;
        }

        if (newValue is not null)
        {
            newValue.Children.CollectionChanged += OnSelectedTreeChildrenChanged;
        }

        if (EditingBrowserItemId is not null)
        {
            CancelBrowserItemRename(restoreFocus: false);
        }

        RefreshBrowserItemsForSelection();
        OnPropertyChanged(nameof(IsDeleteEnabled));
        OnPropertyChanged(nameof(IsPropertiesEnabled));
        DeleteItemCommand.NotifyCanExecuteChanged();
        RenameItemCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
        OpenPropertiesCommand.NotifyCanExecuteChanged();
        OpenFromOriginalLocationCommand.NotifyCanExecuteChanged();
        ExpandSelectionCommand.NotifyCanExecuteChanged();
        CollapseSelectionCommand.NotifyCanExecuteChanged();
        NavigateToFolderCommand.NotifyCanExecuteChanged();
        NavigateToParentFolderCommand.NotifyCanExecuteChanged();
        RefreshCollectionsMenuItems();
        ToggleCollectionForEntriesCommand.NotifyCanExecuteChanged();
        RefreshTreeContextMenuItems();
        RefreshTopMenuState();
    }

    private void OnSelectedTreeChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshTreeContextMenuItems();
        RefreshTopMenuState();
    }

    private void StartOperation(string initialStatus)
    {
        statusTransitions.Clear();
        progressTransitions.Clear();
        IsProgressVisible = true;
        ProgressValue = 0;
        TrackProgress(0);
        SetStatus(initialStatus);
    }

    /// <summary>Hides the operation progress without replacing the status the deletion sets next.</summary>
    private void EndDeleteProgress()
    {
        IsProgressVisible = false;
        ProgressValue = 0;
    }

    /// <summary>
    /// Applies a deletion progress update from the background delete loop. The bar is percent-driven by the
    /// known number of records, so a large subtree keeps moving instead of looking hung.
    /// </summary>
    private void ReportDeletionProgress(int value)
    {
        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            if (IsProgressVisible)
            {
                SetProgress(value);
            }

            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (IsProgressVisible)
            {
                SetProgress(value);
            }
        });
    }

    partial void OnIsProgressVisibleChanged(bool value)
    {
        if (value && commandHintOwner is { } owner)
        {
            ClearCommandHint(owner);
        }

        if (value && transientStatusTimer is not null)
        {
            StatusText = DefaultStatusText;
        }

        OnPropertyChanged(nameof(IsDeleteEnabled));
        DeleteItemCommand.NotifyCanExecuteChanged();
    }

    private sealed class DeletionProgressReporter(MainWindowViewModel viewModel) : IProgress<int>
    {
        public void Report(int value) => viewModel.ReportDeletionProgress(value);
    }

    private void SetProgress(int value, string? status = null)
    {
        ProgressValue = Math.Clamp(value, 0, 100);
        TrackProgress(ProgressValue);
        if (!string.IsNullOrWhiteSpace(status))
        {
            SetStatus(status);
        }
    }

    private void CompleteOperation()
    {
        SetProgress(100);
        SetStatus(DefaultStatusText);
        IsProgressVisible = false;
        ProgressValue = 0;
        TrackProgress(0);
    }

    private void SetStatus(string value)
    {
        StatusText = value;
        statusTransitions.Add(value);
    }

    private void TrackProgress(int value)
    {
        progressTransitions.Add(value);
    }

    partial void OnSelectedBrowserItemChanged(CatalogDocument? value)
    {
        if (value is null)
        {
            if (selectedBrowserItems.Count > 0)
            {
                SelectedBrowserItems = new List<CatalogDocument>();
            }
        }
        else if (selectedBrowserItems.Count <= 1 ||
                 !selectedBrowserItems
                     .OfType<CatalogDocument>()
                     .Any(item => string.Equals(item.Id, value.Id, StringComparison.Ordinal)))
        {
            SelectedBrowserItems = new List<CatalogDocument> { value };
        }

        OnPropertyChanged(nameof(IsDeleteEnabled));
        OnPropertyChanged(nameof(IsPropertiesEnabled));
        OnPropertyChanged(nameof(IsCopyEnabled));
        OnPropertyChanged(nameof(IsCutEnabled));
        DeleteItemCommand.NotifyCanExecuteChanged();
        RenameItemCommand.NotifyCanExecuteChanged();
        OpenPropertiesCommand.NotifyCanExecuteChanged();
        OpenFromOriginalLocationCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
        CutCommand.NotifyCanExecuteChanged();
        ExpandSelectionCommand.NotifyCanExecuteChanged();
        CollapseSelectionCommand.NotifyCanExecuteChanged();
        RefreshTopMenuState();
        FillMissingDataCommand.NotifyCanExecuteChanged();
        ApplyBrowserItemStatusCommand.NotifyCanExecuteChanged();
        ToggleTagForEntriesCommand.NotifyCanExecuteChanged();
        RefreshTagsMenuItems();
        RefreshCollectionsMenuItems();
        RefreshFeatureContextMenus();
        ToggleCollectionForEntriesCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedBrowserItemsChanged(System.Collections.IList value)
    {
        lock (viewRefreshLock)
        {
            var first = value.Count > 0 ? value[0] as CatalogDocument : null;

            if (value.Count > 0)
            {
                if (!ReferenceEquals(selectedBrowserItem, first))
                {
                    selectedBrowserItem = first;
                    OnPropertyChanged(nameof(SelectedBrowserItem));
                }
            }
            else if (selectedBrowserItem is not null)
            {
                selectedBrowserItem = null;
                OnPropertyChanged(nameof(SelectedBrowserItem));
            }

            OnPropertyChanged(nameof(IsDeleteEnabled));
            OnPropertyChanged(nameof(IsPropertiesEnabled));
            OnPropertyChanged(nameof(IsCopyEnabled));
            OnPropertyChanged(nameof(IsCutEnabled));
            DeleteItemCommand.NotifyCanExecuteChanged();
            RenameItemCommand.NotifyCanExecuteChanged();
            OpenPropertiesCommand.NotifyCanExecuteChanged();
            OpenFromOriginalLocationCommand.NotifyCanExecuteChanged();
            CopyCommand.NotifyCanExecuteChanged();
            CutCommand.NotifyCanExecuteChanged();
            ExpandSelectionCommand.NotifyCanExecuteChanged();
            CollapseSelectionCommand.NotifyCanExecuteChanged();
            RefreshTopMenuState();
            FillMissingDataCommand.NotifyCanExecuteChanged();
            ApplyBrowserItemStatusCommand.NotifyCanExecuteChanged();
            ToggleTagForEntriesCommand.NotifyCanExecuteChanged();
            RefreshTagsMenuItems();
            RefreshCollectionsMenuItems();
            RefreshFeatureContextMenus();
            ToggleCollectionForEntriesCommand.NotifyCanExecuteChanged();
        }
    }

    private void InvalidatePreviewImageCache() => mediaPreviewImages.ClearCache();

    partial void OnCurrentViewModeChanged(BrowserViewMode value)
    {
        OnPropertyChanged(nameof(IsTilesViewChecked));
        OnPropertyChanged(nameof(IsSmallIconsViewChecked));
        OnPropertyChanged(nameof(IsLargeIconsViewChecked));
        OnPropertyChanged(nameof(IsListViewChecked));
        OnPropertyChanged(nameof(IsDetailsViewChecked));
        OnPropertyChanged(nameof(IsDetailsMode));
        OnPropertyChanged(nameof(IsListMode));
        OnPropertyChanged(nameof(IsSmallIconsMode));
        OnPropertyChanged(nameof(IsLargeIconsMode));
        OnPropertyChanged(nameof(IsIconGridMode));
        OnPropertyChanged(nameof(IsListLikeMode));
        OnPropertyChanged(nameof(IsTilesMode));
        OnPropertyChanged(nameof(BrowserIconFontSize));
        OnPropertyChanged(nameof(BrowserGridItemWidth));
        OnPropertyChanged(nameof(BrowserGridItemHeight));
        OnPropertyChanged(nameof(ShowDetailsColumns));
        RaiseToolbarStateChanged();
        RefreshTopMenuState();
    }

    partial void OnCurrentSortModeChanged(string value)
    {
        CurrentSortMode = NormalizeSortMode(value);
        OnPropertyChanged(nameof(IsSortByNameChecked));
        OnPropertyChanged(nameof(IsSortByTypeChecked));
        OnPropertyChanged(nameof(IsSortBySizeChecked));
        RefreshTopMenuState();
    }

    private bool IsSortMode(string? expected)
    {
        return !string.IsNullOrWhiteSpace(expected)
               && string.Equals(
                   NormalizeSortMode(CurrentSortMode),
                   NormalizeSortMode(expected),
                   StringComparison.Ordinal);
    }

    /// <summary>
    /// Maps a saved or clicked sort value onto a catalog column. Unknown values fall back to Name.
    /// </summary>
    private static string NormalizeSortMode(string? sortMode)
    {
        var definition = DetailsColumnsCatalog.Find(sortMode?.Trim());
        if (definition is null)
        {
            return "Name";
        }

        return definition.Id.ToLowerInvariant() switch
        {
            DetailsColumnsCatalog.NameId => "Name",
            DetailsColumnsCatalog.TypeId => "Type",
            DetailsColumnsCatalog.SizeId => "Size",
            _ => definition.Id
        };
    }

    private static string GetSortColumnLabel(string sortMode)
    {
        return DetailsColumnsCatalog.Find(sortMode)?.DisplayHeader
               ?? DetailsColumnsCatalog.Find(DetailsColumnsCatalog.NameId)!.DisplayHeader;
    }

    partial void OnIsDirtyDocumentChanged(bool value)
    {
        OnPropertyChanged(nameof(IsSaveEnabled));
        SaveCatalogCommand.NotifyCanExecuteChanged();
        RefreshTopMenuState();
    }

    partial void OnIsOpenEnabledChanged(bool value)
    {
        RefreshTopMenuState();
    }

    partial void OnIsSaveAsEnabledChanged(bool value)
    {
        RefreshTopMenuState();
    }

    partial void OnIsExportEnabledChanged(bool value)
    {
        RefreshTopMenuState();
    }

    partial void OnProgressValueChanged(int value)
    {
        OnPropertyChanged(nameof(ProgressText));
    }

    partial void OnClipboardItemChanged(CatalogDocument? value)
    {
        OnPropertyChanged(nameof(IsPasteEnabled));
        PasteCommand.NotifyCanExecuteChanged();
        RefreshTopMenuState();
    }

    partial void OnIsStatusBarVisibleChanged(bool value)
    {
        RaiseToolbarStateChanged();
        RefreshTopMenuState();
    }

    private IReadOnlyList<MainMenuItemViewModel> BuildTopMenuItems()
    {
        var undoGesture = OperatingSystem.IsMacOS() ? "Meta+Z" : "Ctrl+Z";
        var redoGesture = OperatingSystem.IsMacOS() ? "Meta+Shift+Z" : "Ctrl+Y";

        var menuItems = new List<MainMenuItemViewModel>
        {
            new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(TextKeys.File),
                Description = LocalizationService.Current.Get("core.menu.commands.file_menu"),
                Items =
                [
                    new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.New), HotKey = "Ctrl+N", InputGesture = "Ctrl+N", Command = NewCatalogCommand },
                    Separator(),
                    new MainMenuItemViewModel
                    {
                        Key = "file_open",
                        Header = LocalizationService.Current.Get(TextKeys.Open),
                        HotKey = "Ctrl+O",
                        InputGesture = "Ctrl+O",
                        Command = OpenCatalogCommand,
                        IsEnabled = IsOpenEnabled
                    },
                    new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Save), HotKey = "Ctrl+S", InputGesture = "Ctrl+S", Command = SaveCatalogCommand },
                    new MainMenuItemViewModel
                    {
                        Key = "file_save_as",
                        Header = LocalizationService.Current.Get(TextKeys.SaveAs),
                        HotKey = "F12",
                        InputGesture = "F12",
                        Command = SaveCatalogAsCommand,
                        IsEnabled = IsSaveAsEnabled
                    },
                    Separator(),
                    new MainMenuItemViewModel
                    {
                        Key = "file_export",
                        Header = LocalizationService.Current.Get(TextKeys.ExportFileMenu),
                        Command = ExportCatalogCommand,
                        IsEnabled = IsExportEnabled
                    },
                    ..GetFilePluginMenuItems(),
                    new MainMenuItemViewModel
                        { Header = LocalizationService.Current.Get(TextKeys.Properties), HotKey = "Alt+Enter", InputGesture = "Alt+Enter", Command = OpenPropertiesCommand },
                    Separator(),
                    new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Exit), Command = ExitApplicationCommand }
                ]
            },
            new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(TextKeys.Edit),
                Description = LocalizationService.Current.Get("core.menu.commands.edit_menu"),
                Items =
                [
                    new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Undo), HotKey = undoGesture, InputGesture = undoGesture, Command = UndoCommand },
                    new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Redo), HotKey = redoGesture, InputGesture = redoGesture, Command = RedoCommand },
                    Separator(),
                    new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Add), HotKey = "F2", InputGesture = "F2", Command = AddItemCommand },
                    new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Delete), InputGesture = "Delete", Command = DeleteItemCommand },
                    new MainMenuItemViewModel
                    {
                        Key = "edit_status",
                        Header = LocalizationService.Current.Get(TextKeys.Status),
                        Description = LocalizationService.Current.Get("core.menu.commands.status_menu"),
                        IsEnabled = IsDeleteEnabled,
                        Items = BuildStatusMenuItems()
                    },
                    Separator(),
                    new MainMenuItemViewModel
                    {
                        Key = "edit_find",
                        Header = LocalizationService.Current.Get(TextKeys.Find),
                        HotKey = "Ctrl+F",
                        InputGesture = "Ctrl+F",
                        Icon = CheckedIcon(IsQuickFilterOpen),
                        Command = FindCatalogCommand
                    },
                    new MainMenuItemViewModel
                        { Header = LocalizationService.Current.Get(TextKeys.AdvancedFind), Command = AdvancedFindCatalogCommand }
                ]
            },
            new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(TextKeys.View),
                Description = LocalizationService.Current.Get("core.menu.commands.view_menu"),
                Items =
                [
                    new MainMenuItemViewModel
                    {
                        Key = "view_toolbars",
                        Header = LocalizationService.Current.Get(UiKeys.Toolbars),
                        Description = LocalizationService.Current.Get("core.menu.commands.toolbars_menu"),
                        Items = BuildToolbarMenuItems()
                    },
                    CheckedMenuItem(IsStatusBarVisible, LocalizationService.Current.Get(TextKeys.StatusBar), ToggleStatusBarCommand, key: "statusbar"),
                    Separator(),
                    CheckedMenuItem(IsTilesViewChecked, LocalizationService.Current.Get(TextKeys.Tiles), SetViewModeCommand, "Tiles", "view_tiles"),
                    CheckedMenuItem(IsSmallIconsViewChecked, LocalizationService.Current.Get(TextKeys.SmallIcons2), SetViewModeCommand, "SmallIcons",
                        "view_small"),
                    CheckedMenuItem(IsLargeIconsViewChecked, LocalizationService.Current.Get(TextKeys.LargeIconsMenu), SetViewModeCommand, "LargeIcons",
                        "view_large"),
                    CheckedMenuItem(IsListViewChecked, LocalizationService.Current.Get(TextKeys.List), SetViewModeCommand, "List", "view_list"),
                    CheckedMenuItem(IsDetailsViewChecked, LocalizationService.Current.Get(TextKeys.Details), SetViewModeCommand, "Details", "view_details"),
                    Separator(),
                    new MainMenuItemViewModel
                    {
                        Header = LocalizationService.Current.Get(TextKeys.ArrangeIconsBy2),
                        Description = LocalizationService.Current.Get("core.menu.commands.arrange_menu"),
                        Items = BuildArrangeByMenuItems()
                    },
                    new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Refresh), HotKey = "F5", InputGesture = "F5", Command = RefreshCommand }
                ]
            },
            new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(TextKeys.Tools),
                Description = LocalizationService.Current.Get("core.menu.commands.tools_menu"),
                Items = GetToolsMenuItems()
            },
            new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(TextKeys.Help),
                Description = LocalizationService.Current.Get("core.menu.commands.help_menu"),
                Items =
                [
                    new MainMenuItemViewModel
                        { Header = LocalizationService.Current.Get(TextKeys.ProjectWebsiteInSourceForgeNET), Command = OpenProjectWebsiteCommand },
                    new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.ProjectAreaInGitHub), Command = OpenGithubAreaCommand },
                    Separator(),
                    new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.About), Command = OpenAboutCommand }
                ]
            }
        };

        return menuItems;
    }

    /// <summary>
    /// File-menu contributions sit in their own group between Export and Properties. When no plugin
    /// contributes, the group is absent entirely, so the File menu keeps no separator for an empty section.
    /// </summary>
    private IReadOnlyList<MainMenuItemViewModel> GetFilePluginMenuItems()
    {
        var contributions = menuExtensionManager.GetMenuContributions("File");
        if (contributions.Count == 0)
        {
            return [];
        }

        var items = new List<MainMenuItemViewModel> { Separator() };
        foreach (var contribution in contributions)
        {
            var commandId = contribution.CommandId;
            items.Add(new MainMenuItemViewModel
            {
                Key = FilePluginMenuKey(commandId),
                Header = contribution.Title,
                Description = contribution.Description,
                Command = new RelayCommand(() => _ = ExecutePluginMenuCommandAsync(commandId)),
                IsEnabled = CanExecuteFilePluginContribution(contribution)
            });
        }

        items.Add(Separator());
        return items;
    }

    private static string FilePluginMenuKey(string commandId) => "file_plugin_" + commandId;

    private const string SplitPluginCommandId = "skycd.split";
    private bool hasRewritableFormat = true;

    private bool CanExecuteFilePluginContribution(MenuContribution contribution) =>
        string.Equals(contribution.CommandId, SplitPluginCommandId, StringComparison.OrdinalIgnoreCase)
            ? CanSplitCatalog()
            : !contribution.RequiresWritableFormat || IsSaveAsEnabled;

    private bool CanSplitCatalog()
    {
        if (isDisposed || IsCatalogLoading || !hasRewritableFormat)
        {
            return false;
        }

        IReadOnlyList<CatalogDocument>? entries = catalogRepository?.GetAll() ?? inMemoryCatalogEntries;
        return entries is { Count: > 1 }
            || (entries is { Count: 1 } && entries[0].Id != DropDestination.LibraryRootId);
    }

    private IReadOnlyList<MainMenuItemViewModel> GetToolsMenuItems()
    {
        var toolsMenuItems = new List<MainMenuItemViewModel>
        {
            new MainMenuItemViewModel
                { Header = LocalizationService.Current.Get(TextKeys.Options), HotKey = "Ctrl+Alt+O", InputGesture = "Ctrl+Alt+O", Command = OpenOptionsCommand },
            new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(TextKeys.SaveCurrentSearchAsCollection),
                Command = SaveCurrentSearchAsCollectionCommand
            },
            new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(UiKeys.FillMissingData),
                Command = FillMissingDataCommand
            }
        };

        // Add plugin menu contributions to Tools menu
        var menuContributions = menuExtensionManager.GetMenuContributions("Tools");
        if (menuContributions.Any())
        {
            toolsMenuItems.Add(Separator());

            foreach (var contribution in menuContributions)
            {
                toolsMenuItems.Add(new MainMenuItemViewModel
                {
                    Key = contribution.CommandId,
                    Header = contribution.Title,
                    Description = contribution.Description,
                    Command = new RelayCommand(() => _ = ExecutePluginMenuCommandAsync(contribution.CommandId))
                });
            }
        }

        return toolsMenuItems;
    }

    private static readonly HashSet<string> CatalogDescriptionCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "skycd.gendesc.nfo",
        "skycd.gendesc.description"
    };

    // Plugin commands that wait on a dialog or on external work run uncancellable by timeout; they own their
    // progress reporting and cancel affordance, so the ordinary plugin budget would abort them mid-interaction.
    private static readonly HashSet<string> InteractivePluginCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "motion-detector.capture",
        "skycd.loans.contacts",
        SplitPluginCommandId
    };

    internal static TimeSpan PluginMenuTimeout(string commandId) =>
        CatalogDescriptionCommands.Contains(commandId) || InteractivePluginCommands.Contains(commandId)
            ? Timeout.InfiniteTimeSpan
            : TimeSpan.FromSeconds(30);

    internal async Task ExecutePluginMenuCommandAsync(string commandId)
    {
        if (string.Equals(commandId, SplitPluginCommandId, StringComparison.OrdinalIgnoreCase) && !CanSplitCatalog())
        {
            return;
        }

        var isCatalogDescriptionCommand = CatalogDescriptionCommands.Contains(commandId);
        var entryId = isCatalogDescriptionCommand
            ? GetSelectedDescriptionFile()?.Id
            : ActivePane == ActivePane.Tree ? SelectedTreeNode?.Key : SelectedBrowserItem?.Id ?? SelectedTreeNode?.Key;
        if (isCatalogDescriptionCommand && string.IsNullOrWhiteSpace(entryId))
        {
            return;
        }

        var owner = menuExtensionManager.GetCommandOwner(commandId) as ICatalogFeaturePluginCapability;
        var features = catalogFeatures;
        if (owner is not null && features?.GetOwnedEntryCommand(owner, commandId) is { AppliesTo: not null } entryCommand)
        {
            await features.ExecuteOwnedEntryCommandAsync(owner, entryCommand.CommandId, GetFeatureSelection());
            return;
        }


        if (pluginCommandCancellation is not null) { pluginCommandCancellation.Cancel(); return; }
        using var cancellation = new CancellationTokenSource();
        pluginCommandCancellation = cancellation;
        try
        {
            StatusText = LocalizationService.Current.Format(TextKeys.ExecutingPluginCommand, commandId);

            var hostApi = new ViewModelHostCommandApi(this);
            var context = new MenuCommandContext
            {
                ActiveCatalogId = null,
                SelectedNodeId = null,
                Properties = entryId is { Length: > 0 }
                    ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["EntryId"] = entryId }
                    : null,
                HostApi = hostApi
            };

            var result = await menuExtensionManager.ExecuteAsync(commandId, context,
                PluginMenuTimeout(commandId), cancellation.Token);

            if (result.TimedOut)
            {
                StatusText = LocalizationService.Current.Format(TextKeys.PluginCommandTimedOut, commandId);
            }
            else if (!result.Success)
            {
                StatusText = string.IsNullOrWhiteSpace(result.Error)
                    ? LocalizationService.Current.Format(TextKeys.PluginCommandFailed, commandId)
                    : LocalizationService.Current.Format(TextKeys.PluginCommandFailed2, result.Error);
            }
            else if (!hostApi.Notified)
            {
                // A notification the command issued explains its outcome better than the generic status, so it
                // stays in the status bar instead of being replaced a frame later.
                StatusText = LocalizationService.Current.Get(TextKeys.Done);
            }
        }
        catch (Exception ex)
        {
            StatusText = LocalizationService.Current.Format(TextKeys.PluginCommandError, ex.Message);
        }
        finally { pluginCommandCancellation = null; }
    }

    private sealed class ViewModelHostCommandApi(MainWindowViewModel viewModel) : IDescriptionHostApi
    {
        private readonly string? catalogPath = viewModel.CurrentCatalogPath;
        private readonly string? descriptionEntryId = viewModel.GetSelectedBrowserItems() is { Count: 1 } selected ? selected[0].Id : null;

        /// <summary>Gets whether the command issued a notification that must outlive its completion status.</summary>
        public bool Notified { get; private set; }

        public Task<DescriptionContext> GetDescriptionContextAsync(DescriptionContextOptions options, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (viewModel.isDisposed || catalogPath != viewModel.CurrentCatalogPath || descriptionEntryId is null || viewModel.catalogRepository is null)
                throw new DescriptionContextChangedException();
            return Task.FromResult(new CatalogDescriptionService(viewModel.catalogRepository, viewModel.mediaCacheStore).Build(descriptionEntryId, options));
        }

        public async Task SaveGeneratedDescriptionAsync(DescriptionContext context, GeneratedDescription description, CancellationToken cancellationToken)
        {
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (viewModel.isDisposed || catalogPath != viewModel.CurrentCatalogPath || descriptionEntryId != context.EntryId || viewModel.catalogRepository is null)
                    throw new DescriptionContextChangedException();
                new CatalogDescriptionService(viewModel.catalogRepository, viewModel.mediaCacheStore).Save(context, description);
                viewModel.MarkCatalogEdited(isUndoRecorded: false);
                viewModel.RefreshBrowserItemsForSelection();
            });
        }

        public Task NavigateToNodeAsync(long nodeId, CancellationToken cancellationToken = default)
        {
            viewModel.StatusText = LocalizationService.Current.Format(TextKeys.NavigatedToNode, nodeId);
            return Task.CompletedTask;
        }

        public async Task NotifyAsync(string message, CancellationToken cancellationToken = default)
        {
            await viewModel.ReportCaptureMessageAsync(message, cancellationToken);
            Notified = true;
        }
    }

    private static MainMenuItemViewModel Separator()
    {
        return new MainMenuItemViewModel { Header = "-" };
    }

    private static IReadOnlyList<MainMenuItemViewModel> NormalizeMenuSeparators(IEnumerable<MainMenuItemViewModel> items)
    {
        var result = new List<MainMenuItemViewModel>();
        foreach (var item in items)
        {
            if (item.Header == "-" && (result.Count == 0 || result[^1].Header == "-"))
            {
                continue;
            }

            result.Add(item);
        }

        if (result.Count > 0 && result[^1].Header == "-")
        {
            result.RemoveAt(result.Count - 1);
        }

        return result;
    }

    private void RefreshTopMenuState()
    {
        RefreshToolbarCommandState();
        lock (viewRefreshLock)
        {
            ApplyMenuState(topMenuItems);
            ApplyMenuState(browserContextMenuItems);
            ApplyMenuState(treeContextMenuItems);
        }
    }

    private void ApplyMenuState(IEnumerable<MainMenuItemViewModel> menuItems)
    {
        var byKey = FlattenMenuItems(menuItems)
            .Where(item => !string.IsNullOrWhiteSpace(item.Key))
            .ToDictionary(item => item.Key!, StringComparer.Ordinal);

        SetMenuChecked(byKey, "statusbar", IsStatusBarVisible, LocalizationService.Current.Get(TextKeys.StatusBar));
        SetMenuChecked(byKey, "edit_find", IsQuickFilterOpen, LocalizationService.Current.Get(TextKeys.Find));
        SetMenuChecked(byKey, "view_tiles", IsTilesViewChecked, LocalizationService.Current.Get(TextKeys.Tiles));
        SetMenuChecked(byKey, "view_small", IsSmallIconsViewChecked, LocalizationService.Current.Get(TextKeys.SmallIcons2));
        SetMenuChecked(byKey, "view_large", IsLargeIconsViewChecked, LocalizationService.Current.Get(TextKeys.LargeIconsMenu));
        SetMenuChecked(byKey, "view_list", IsListViewChecked, LocalizationService.Current.Get(TextKeys.List));
        SetMenuChecked(byKey, "view_details", IsDetailsViewChecked, LocalizationService.Current.Get(TextKeys.Details));
        foreach (var definition in DetailsColumnsCatalog.All)
        {
            SetMenuChecked(byKey, "sort_" + definition.Id, IsSortMode(definition.Id), definition.MenuHeader);
        }
        SetMenuEnabled(byKey, "edit_status", IsDeleteEnabled);
        SetMenuEnabled(byKey, "file_open", IsOpenEnabled);
        SetMenuEnabled(byKey, "file_save_as", IsSaveAsEnabled);
        SetMenuEnabled(byKey, "file_export", IsExportEnabled);
        foreach (var contribution in menuExtensionManager.GetMenuContributions("File")
                     .Where(static contribution => contribution.RequiresWritableFormat))
        {
            SetMenuEnabled(byKey, FilePluginMenuKey(contribution.CommandId), CanExecuteFilePluginContribution(contribution));
        }

        var fileContributions = menuExtensionManager.GetMenuContributions("File");
        var localFileCommands = fileContributions
            .Where(contribution => contribution.RequiresLocalFile && !CatalogDescriptionCommands.Contains(contribution.CommandId))
            .ToArray();
        if (localFileCommands.Length > 0)
        {
            var selectedLocalFile = IsSelectedLocalFile();
            foreach (var contribution in localFileCommands)
            {
                SetMenuEnabled(byKey, FilePluginMenuKey(contribution.CommandId), selectedLocalFile);
            }
        }
        foreach (var command in catalogFeatures?.GetEntryCommands() ?? [])
        {
            var enabled = CanExecuteFeatureCommand(command);
            SetMenuEnabled(byKey, command.CommandId, enabled);
            if (command.AppliesTo is not null)
            {
                SetMenuEnabled(byKey, FilePluginMenuKey(command.CommandId),
                    enabled && (!localFileCommands.Any(item => item.CommandId == command.CommandId) || IsSelectedLocalFile()));
            }
        }

        if (fileContributions.Any(contribution => CatalogDescriptionCommands.Contains(contribution.CommandId)))
        {
            var descriptionFileSelected = GetSelectedDescriptionFile() is not null;
            foreach (var commandId in CatalogDescriptionCommands)
                SetMenuEnabled(byKey, FilePluginMenuKey(commandId), descriptionFileSelected);
        }

        SetMenuItems(byKey, "edit_status", BuildStatusMenuItems());
    }

    private static IEnumerable<MainMenuItemViewModel> FlattenMenuItems(IEnumerable<MainMenuItemViewModel> items)
    {
        foreach (var item in items)
        {
            yield return item;
            foreach (var child in FlattenMenuItems(item.Items))
            {
                yield return child;
            }
        }
    }

    private static void SetMenuChecked(
        IReadOnlyDictionary<string, MainMenuItemViewModel> byKey,
        string key,
        bool isChecked,
        string title)
    {
        if (byKey.TryGetValue(key, out var item))
        {
            item.Header = title;
            item.Icon = CheckedIcon(isChecked);
        }
    }

    private static void SetMenuEnabled(
        IReadOnlyDictionary<string, MainMenuItemViewModel> byKey,
        string key,
        bool isEnabled)
    {
        if (byKey.TryGetValue(key, out var item))
        {
            item.IsEnabled = isEnabled;
        }
    }

    private static void SetMenuItems(
        IReadOnlyDictionary<string, MainMenuItemViewModel> byKey,
        string key,
        IReadOnlyList<MainMenuItemViewModel> items)
    {
        if (byKey.TryGetValue(key, out var item))
        {
            item.Items = items;
        }
    }

    private static object CheckedIcon(bool isChecked)
    {
        return isChecked ? "✓" : "\u00A0";
    }

    private static MainMenuItemViewModel CheckedMenuItem(
        bool isChecked,
        string title,
        IRelayCommand command,
        object? commandParameter = null,
        string? key = null)
    {
        return new MainMenuItemViewModel
        {
            Key = key,
            Header = title,
            Icon = CheckedIcon(isChecked),
            Command = command,
            CommandParameter = commandParameter
        };
    }

    /// <summary>
    /// Builds the Arrange submenu from the catalog so every sortable column, including contributed ones,
    /// is offered and its checkmark follows the active details sort.
    /// </summary>
    private IReadOnlyList<MainMenuItemViewModel> BuildArrangeByMenuItems()
    {
        return DetailsColumnsCatalog.All
            .Select(definition => CheckedMenuItem(
                IsSortMode(definition.Id),
                definition.MenuHeader,
                SetSortModeCommand,
                definition.Id,
                "sort_" + definition.Id))
            .ToList();
    }

    private IReadOnlyList<MainMenuItemViewModel> BuildBrowserContextMenuItems()
    {
        return NormalizeMenuSeparators(
        [
            new MainMenuItemViewModel
            {
                Key = "edit_status",
                Header = LocalizationService.Current.Get(TextKeys.Status),
                Description = LocalizationService.Current.Get("core.menu.commands.status_menu"),
                Items = BuildStatusMenuItems()
            },
            new MainMenuItemViewModel
            {
                Key = "edit_collections",
                Header = LocalizationService.Current.Get(UiKeys.Collections),
                Description = LocalizationService.Current.Get("core.menu.commands.collections_menu"),
                Items = BuildCollectionsMenuItems()
            },
            Separator(),
            new MainMenuItemViewModel
            {
                Key = "edit_tags",
                Header = LocalizationService.Current.Get(UiKeys.Tags),
                Description = LocalizationService.Current.Get("core.menu.commands.tags_menu"),
                Items = BuildTagsMenuItems()
            },
            new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(TextKeys.View),
                Description = LocalizationService.Current.Get("core.menu.commands.view_menu"),
                Items =
                [
                    CheckedMenuItem(IsSmallIconsViewChecked, LocalizationService.Current.Get(TextKeys.SmallIcons2), SetViewModeCommand,
                        "SmallIcons", "view_small"),
                    CheckedMenuItem(IsLargeIconsViewChecked, LocalizationService.Current.Get(TextKeys.LargeIconsMenu), SetViewModeCommand,
                        "LargeIcons", "view_large"),
                    CheckedMenuItem(IsListViewChecked, LocalizationService.Current.Get(TextKeys.List), SetViewModeCommand, "List", "view_list"),
                    CheckedMenuItem(IsDetailsViewChecked, LocalizationService.Current.Get(TextKeys.Details), SetViewModeCommand,
                        "Details", "view_details"),
                    CheckedMenuItem(IsTilesViewChecked, LocalizationService.Current.Get(TextKeys.Tiles), SetViewModeCommand,
                        "Tiles", "view_tiles")
                ]
            },
            Separator(),
            new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(TextKeys.ArrangeIconsBy2),
                Description = LocalizationService.Current.Get("core.menu.commands.arrange_menu"),
                Items = BuildArrangeByMenuItems()
            },
            new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Refresh), Command = RefreshCommand },
            ..BuildCapturePauseMenu(SelectedBrowserItem?.Id),
            ..BuildInternetSourceMenu(SelectedBrowserItem?.Id),
            Separator(),
            BuildOpenFromOriginalLocationMenuItem(),
            Separator(),
            new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Add), HotKey = "F2", InputGesture = "F2", Command = AddItemCommand },
            new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Rename), Command = RenameItemCommand, CommandParameter = "list" },
            new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Delete), InputGesture = "Delete", Command = DeleteItemCommand, CommandParameter = "list" },
            Separator(),
            ..BuildFeatureMenuGroups(),
            Separator(),
            ..BuildFeatureEntryCommandItems(),
            Separator(),
            new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Properties), Command = OpenPropertiesCommand }
        ]);
    }

    /// <summary>True when exactly one local file is selected, which is what file-scoped plugin commands require.</summary>
    private bool IsSelectedLocalFile()
    {
        var document = ActivePane == ActivePane.Tree ? null : SelectedBrowserItem;
        if (ActivePane == ActivePane.Tree && SelectedTreeNode?.Key is { Length: > 0 } key)
        {
            document = (catalogRepository is not null ? catalogRepository.GetAll() : inMemoryCatalogEntries ?? [])
                .FirstOrDefault(entry => entry.Id == key);
        }

        if (document is null)
        {
            return false;
        }

        var catalog = (catalogRepository is not null ? catalogRepository.GetAll() : inMemoryCatalogEntries ?? [])
            .GroupBy(entry => entry.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        return HasLocalSource(document, catalog);
    }

    private CatalogDocument? GetSelectedDescriptionFile()
    {
        if (ActivePane != ActivePane.Tree)
        {
            return GetSelectedBrowserItems() is [{ Type: CatalogDocumentType.File } file] ? file : null;
        }

        return GetSelectedTreeDocument() is { Type: CatalogDocumentType.File } fileInTree ? fileInTree : null;
    }

    private CatalogDocument? GetSelectedTreeDocument() =>
        SelectedTreeNode?.Key is { Length: > 0 } key
            ? catalogRepository?.Get(key) ?? inMemoryCatalogEntries?.FirstOrDefault(entry => entry.Id == key)
            : null;

    private CatalogEntry? GetSelectedCatalogEntry()
    {
        var document = SelectedBrowserItem;
        if (document is null && ActivePane == ActivePane.Tree && SelectedTreeNode?.Key is { Length: > 0 } key)
        {
            document = (catalogRepository is not null ? catalogRepository.GetAll() : inMemoryCatalogEntries ?? [])
                .FirstOrDefault(entry => entry.Id == key);
        }

        return document is null ? null : ToCatalogEntry(document);
    }

    private IReadOnlyList<CatalogEntry> GetFeatureSelection() =>
        ActivePane == ActivePane.Tree
            ? GetSelectedCatalogEntry() is { } entry ? [entry] : []
            : GetSelectedBrowserItems().Select(ToCatalogEntry).ToArray();

    private bool CanExecuteFeatureCommand(EntryCommandContribution command) =>
        CatalogFeatureExtensionManager.CanExecute(command, GetFeatureSelection());

    private IReadOnlyList<MainMenuItemViewModel> BuildFeatureEntryCommandItems()
    {
        // A plugin that already exposes a command through its own menu group keeps it there, so the
        // same command is not listed twice in one context menu.
        var groupedIds = menuExtensionManager.GetMenuContributions()
            .Select(contribution => contribution.CommandId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var commands = (catalogFeatures?.GetEntryCommands() ?? [])
            .Where(command => !groupedIds.Contains(command.CommandId))
            .ToArray();
        if (commands.Length == 0 || GetSelectedCatalogEntry() is null)
        {
            return [];
        }

        var items = new List<MainMenuItemViewModel>();
        foreach (var command in commands)
        {
            var commandId = command.CommandId;
            items.Add(new MainMenuItemViewModel
            {
                Key = commandId,
                Header = command.Title,
                Description = command.Description,
                IsEnabled = CanExecuteFeatureCommand(command),
                Command = new AsyncRelayCommand(() => ExecuteFeatureEntryCommandAsync(commandId))
            });
        }

        return items;
    }

    private Task ExecuteFeatureEntryCommandAsync(string commandId)
    {
        var features = catalogFeatures;
        return features is null
            ? Task.CompletedTask
            : ExecuteFeatureEntryCommandAsync(selection => features.ExecuteEntryCommandAsync(commandId, selection));
    }

    private async Task ExecuteFeatureEntryCommandAsync(Func<IReadOnlyList<CatalogEntry>, Task<bool>> executeAsync)
    {
        var selection = GetFeatureSelection();
        if (selection.Count == 0)
        {
            return;
        }

        try
        {
            await executeAsync(selection);
        }
        catch (Exception exception)
        {
            StatusText = LocalizationService.Current.Format(TextKeys.PluginCommandError, exception.Message);
        }
    }

    private void RefreshFeatureContextMenus()
    {
        lock (viewRefreshLock)
        {
            ReplaceMenuItems(browserContextMenuItems, BuildBrowserContextMenuItems());
            ReplaceMenuItems(treeContextMenuItems, BuildTreeContextMenuItems());
            OnPropertyChanged(nameof(BrowserContextMenuItems));
            OnPropertyChanged(nameof(TreeContextMenuItems));
        }
    }

    private void RefreshTreeContextMenuItems()
    {
        lock (viewRefreshLock)
        {
            ReplaceMenuItems(treeContextMenuItems, BuildTreeContextMenuItems());
        }
    }

    private static bool IsHostMenuLocation(string location) =>
        string.Equals(location, "Tools", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(location, "File", StringComparison.OrdinalIgnoreCase);

    private bool IsPluginMenuEntryCommandEnabled(string commandId) =>
        menuExtensionManager.GetCommandOwner(commandId) is not ICatalogFeaturePluginCapability owner
        || catalogFeatures?.GetOwnedEntryCommand(owner, commandId) is not { AppliesTo: not null } command
        || CanExecuteFeatureCommand(command);

    private IReadOnlyList<MainMenuItemViewModel> BuildFeatureMenuGroups()
    {
        var groups = menuExtensionManager.GetMenuContributions()
            .Where(contribution => !IsHostMenuLocation(contribution.Location))
            .GroupBy(contribution => contribution.Location, StringComparer.OrdinalIgnoreCase)
            .Where(group => !string.IsNullOrWhiteSpace(group.Key))
            .ToArray();
        if (groups.Length == 0)
        {
            return [];
        }

        var items = new List<MainMenuItemViewModel>();
        foreach (var group in groups)
        {
            items.Add(new MainMenuItemViewModel
            {
                Key = "feature_" + group.Key,
                Header = group.Key,
                Items =
                [
                    .. group.Select(contribution => new MainMenuItemViewModel
                    {
                        Key = contribution.CommandId,
                        Header = contribution.Title,
                        Description = contribution.Description,
                        IsEnabled = IsPluginMenuEntryCommandEnabled(contribution.CommandId),
                        Command = new RelayCommand(() => _ = ExecutePluginMenuCommandAsync(contribution.CommandId))
                    })
                ]
            });
        }

        return items;
    }

    private IReadOnlyList<MainMenuItemViewModel> BuildTreeExpansionMenuItems() =>
        SelectedTreeNode is { Children.Count: > 0 }
            ?
            [
                new MainMenuItemViewModel
                {
                    Header = LocalizationService.Current.Get(TextKeys.Expand),
                    Command = ExpandSelectionCommand,
                    CommandParameter = "tree"
                },
                new MainMenuItemViewModel
                {
                    Header = LocalizationService.Current.Get(TextKeys.Collapse),
                    Command = CollapseSelectionCommand,
                    CommandParameter = "tree"
                },
                Separator()
            ]
            : [];

    private IReadOnlyList<MainMenuItemViewModel> BuildTreeContextMenuItems()
    {
        return NormalizeMenuSeparators(
        [
            .. BuildTreeExpansionMenuItems(),
            new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(TextKeys.View),
                Description = LocalizationService.Current.Get("core.menu.commands.view_menu"),
                Items =
                [
                    CheckedMenuItem(IsSmallIconsViewChecked, LocalizationService.Current.Get(TextKeys.SmallIcons2), SetViewModeCommand,
                        "SmallIcons", "view_small"),
                    CheckedMenuItem(IsLargeIconsViewChecked, LocalizationService.Current.Get(TextKeys.LargeIconsMenu), SetViewModeCommand,
                        "LargeIcons", "view_large"),
                    CheckedMenuItem(IsListViewChecked, LocalizationService.Current.Get(TextKeys.List), SetViewModeCommand, "List", "view_list"),
                    CheckedMenuItem(IsDetailsViewChecked, LocalizationService.Current.Get(TextKeys.Details), SetViewModeCommand,
                        "Details", "view_details"),
                    CheckedMenuItem(IsTilesViewChecked, LocalizationService.Current.Get(TextKeys.Tiles), SetViewModeCommand,
                        "Tiles", "view_tiles")
                ]
            },
            Separator(),
            new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(TextKeys.ArrangeIconsBy2),
                Description = LocalizationService.Current.Get("core.menu.commands.arrange_menu"),
                Items = BuildArrangeByMenuItems()
            },
            new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Refresh), Command = RefreshCommand },
            ..BuildCapturePauseMenu(SelectedTreeNode?.Key),
            ..BuildInternetSourceMenu(SelectedTreeNode?.Key),
            Separator(),
            BuildOpenFromOriginalLocationMenuItem(),
            Separator(),
            new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Add), HotKey = "F2", InputGesture = "F2", Command = AddItemCommand },
            new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Rename), Command = RenameItemCommand, CommandParameter = "tree" },
            new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Delete), InputGesture = "Delete", Command = DeleteItemCommand, CommandParameter = "tree" },
            Separator(),
            new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Copy), InputGesture = "Ctrl+C", Command = CopyCommand, CommandParameter = "tree" },
            new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Paste), InputGesture = "Ctrl+V", Command = PasteCommand },
            new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.CutMenu), HotKey = "Ctrl+X", InputGesture = "Ctrl+X", Command = CutCommand },
            Separator(),
            ..BuildFeatureMenuGroups(),
            Separator(),
            ..BuildFeatureEntryCommandItems(),
            Separator(),
            new MainMenuItemViewModel { Header = LocalizationService.Current.Get(TextKeys.Properties), Command = OpenPropertiesCommand }
        ]);
    }

    private void EnsureSeedData()
    {
        if (!shouldSeedDefaultCatalog || catalogRepository is null || catalogRepository.GetAll().Count > 0)
        {
            return;
        }

        foreach (var entry in catalogRepository.CreateDefaultEntries())
        {
            catalogRepository.Save(entry.Id, entry);
        }
    }

    private IReadOnlyList<BrowserTreeNode> GetTreeNodes()
    {
        var source = catalogRepository is not null
            ? catalogRepository.GetAll()
            : inMemoryCatalogEntries ?? [];
        return BuildTreeNodesFromEntries(ApplyCatalogDecorations(source));
    }

    private IReadOnlyList<CatalogDocument> GetBrowserItems(string nodeKey)
    {
        if (nodeKey.Length == 0)
        {
            return catalogRepository?.GetRoots() ??
                (inMemoryCatalogEntries ?? []).Where(item => string.IsNullOrEmpty(item.ParentId)).ToArray();
        }

        if (string.IsNullOrWhiteSpace(nodeKey))
        {
            return [];
        }

        if (catalogRepository is not null)
        {
            return catalogRepository.GetChildrenOf(nodeKey);
        }

        var inMemoryEntries = (inMemoryCatalogEntries ?? [])
            .Where(item => string.Equals(item.ParentId, nodeKey, StringComparison.Ordinal))
            .ToArray();
        return inMemoryEntries;
    }

    /// <summary>
    /// Deletes the given entries together with every descendant, and returns the complete set of documents
    /// that was removed.
    /// </summary>
    /// <returns>
    /// The authoritative snapshot of everything deleted, which is what undo has to restore. Returning it is
    /// the point: the caller cannot reconstruct the descendant set afterwards, because the records are gone.
    /// Documents are read from the repository rather than taken from the caller's list, so the snapshot holds
    /// what was actually stored and not a view-model overlay copy.
    /// </returns>
    private IReadOnlyList<CatalogDocument> DeleteCatalogEntriesFromRepository(IReadOnlyList<CatalogDocument> items,
        IProgress<int>? progress)
    {
        if (catalogRepository is null || items.Count == 0)
        {
            return [];
        }

        var itemIds = items
            .Select(static entry => entry.Id)
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var descendants = catalogRepository.GetDescendantsOf(itemIds);
        var descendantsById = new Dictionary<string, CatalogDocument>(StringComparer.Ordinal);
        foreach (var descendant in descendants)
        {
            if (!string.IsNullOrWhiteSpace(descendant.Id))
            {
                descendantsById.TryAdd(descendant.Id, descendant);
            }
        }

        var allIdsToDelete = itemIds
            .Concat(descendantsById.Keys)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        // The snapshot reuses the documents the descendant walk already loaded; only the selected roots need
        // their own read. One Get per removed id was most of the UI time for a large subtree.
        var rootsById = new Dictionary<string, CatalogDocument>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (!string.IsNullOrWhiteSpace(item.Id))
            {
                rootsById[item.Id] = catalogRepository.Get(item.Id) ?? item;
            }
        }

        var snapshot = new List<CatalogDocument>(allIdsToDelete.Length);
        foreach (var id in allIdsToDelete)
        {
            if (rootsById.TryGetValue(id, out var root))
            {
                snapshot.Add(root);
            }
            else if (descendantsById.TryGetValue(id, out var descendant))
            {
                snapshot.Add(descendant);
            }
        }

        var total = allIdsToDelete.Length;
        var processed = 0;
        DatabaseGate.InBatch(catalogRepository.Collection.Database, () =>
        {
            foreach (var id in allIdsToDelete)
            {
                using var descendantDocument = catalogRepository.Collection.GetDocument(id);
                if (descendantDocument is not null)
                {
                    catalogRepository.Collection.Delete(descendantDocument);
                }

                processed++;
                if (progress is not null && (processed % ProgressReportInterval == 0 || processed == total))
                {
                    progress.Report(Math.Clamp(processed * 100 / total, 0, 100));
                }
            }
        });
        catalogRepository.InvalidateSnapshot();

        return snapshot;
    }

    /// <summary>Applies catalog bookkeeping for documents already removed from the repository.</summary>
    private void ForgetRemovedCatalogEntries(IReadOnlyList<CatalogDocument> removedDocuments)
    {
        foreach (var document in removedDocuments)
        {
            if (!string.IsNullOrWhiteSpace(document.Id))
            {
                ForgetDeletedCatalogEntry(document.Id);
            }
        }

        if (removedDocuments.Any(document => document.Properties.ContainsKey(CatalogRecordProjection.SourceTypeProperty)))
        {
            openCatalogState?.NotifyLiveSourceFoldersChanged();
        }

        // The ancestors of what was removed now total less. The recount happens off the UI thread so a
        // large catalog does not delay the deletion the user just made.
        ScheduleSizeMaintenance(
            removedDocuments
                .Select(static entry => entry.ParentId)
                .Where(static parentId => !string.IsNullOrWhiteSpace(parentId))
                .ToArray());
    }

    private void ForgetDeletedCatalogEntry(string id)
    {
        addedItemsByNodeKey.Remove(id);
        deletedItemNamesByNodeKey.Remove(id);
        renamedBrowserItemNamesByNodeKey.Remove(id);
    }

    /// <summary>
    /// Recounts the given parents and their ancestors on a background thread after a deletion.
    /// </summary>
    /// <remarks>
    /// Totals are derived data read back from the repository when a folder is shown, so the pass needs no UI
    /// refresh of its own. <see cref="CatalogSizeMaintenance"/> recomputes from a fresh snapshot under a gate,
    /// which keeps a recount started before a later change from writing stale numbers over it.
    /// </remarks>
    private void ScheduleSizeMaintenance(IReadOnlyList<string?> parentIds)
    {
        if (catalogRepository is not { } repository || isDisposed || parentIds.Count == 0)
        {
            return;
        }

        var token = sizeMaintenanceLifetime.Token;
        _ = Task.Run(
            () =>
            {
                try
                {
                    CatalogSizeMaintenance.RecalculateAncestors(repository, parentIds);
                }
                catch (Exception)
                {
                    // Best effort: a failed recount leaves the previous totals until the next catalog change.
                }
            },
            token);
    }

    private PropertiesCollection GetBrowserItemInfoProperties(string itemId)
    {
        var document = FindCatalogDocument(itemId);
        if (document is null)
        {
            return new PropertiesCollection();
        }

        var needsContentsState = document.ContentsState == CatalogContentsState.NotScanned &&
            !document.Properties.ContainsKey(TitleOnlyMedia.ContentsStatePropertyKey);
        var isSourceFolder = IsCaptureFolder(document);
        if (!needsContentsState && !isSourceFolder)
        {
            return document.Properties;
        }

        var copy = new PropertiesCollection(document.Properties);
        if (needsContentsState)
        {
            copy[TitleOnlyMedia.ContentsStatePropertyKey] = CatalogContentsState.NotScanned.ToString();
        }
        if (isSourceFolder)
        {
            copy.Remove(CapturePausedProperty);
            copy.Remove(ICaptureCatalogPlacement.SourceIdProperty);
            const string prefix = CaptureConfigurationPrefix;
            const string valuePrefix = CaptureLocalizationValuePrefix;
            var localizer = LocalizationService.Current;
            foreach (var key in copy.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
            {
                var label = localizer.Get(key[prefix.Length..]);
                var value = copy[key];
                if (value is string text && text.StartsWith(valuePrefix, StringComparison.Ordinal))
                {
                    value = localizer.Get(text[valuePrefix.Length..]);
                }
                copy.Remove(key);
                copy[label] = value;
            }
        }
        return copy;
    }

    private static BrowserTreeNode BuildTreeNodeFromLookup(
        CatalogDocument entry,
        IReadOnlyDictionary<string, List<CatalogDocument>> byParent,
        bool isExpanded)
    {
        byParent.TryGetValue(entry.Id, out var childrenOfCurrent);

        var children = (childrenOfCurrent ?? [])
            .Select(child => BuildTreeNodeFromLookup(child, byParent, isExpanded: false))
            .ToArray();

        return new BrowserTreeNode(
            entry.Id,
            entry.Name,
            entry.IconGlyph,
            children,
            isExpanded)
        {
            DecorationIndicator = entry.BadgeText
        };
    }

    private static IReadOnlyList<BrowserTreeNode> BuildTreeNodesFromEntries(IReadOnlyList<CatalogDocument> entries)
    {
        var filteredEntries = entries
            .Where(IsTreeVisibleType)
            .ToList();
        var byParent = filteredEntries
            .GroupBy(
                entry => string.IsNullOrWhiteSpace(entry.ParentId) ? string.Empty : entry.ParentId,
                StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);

        var rootNodes = (byParent.GetValueOrDefault(string.Empty) ?? [])
            .Select(root => BuildTreeNodeFromLookup(root, byParent, isExpanded: true))
            .ToArray();

        // Catalogs with root-level files need a browsable parent even when they have no folder.
        if (entries.Any(entry => string.IsNullOrEmpty(entry.ParentId) && !IsTreeVisibleType(entry)))
        {
            return
            [
                new BrowserTreeNode(string.Empty, LocalizationService.Current.Get(UiKeys.CatalogRoot),
                    CatalogDocumentType.Folder.ResolveIconGlyph(), rootNodes, isExpanded: true)
            ];
        }

        return rootNodes;
    }

    private static bool IsTreeVisibleType(CatalogDocument entry)
    {
        return entry.Type is CatalogDocumentType.Folder or CatalogDocumentType.NetworkFolder or CatalogDocumentType.Media ||
            (entry.Type == CatalogDocumentType.File && entry.ChildrenCount > 0);
    }

    private static bool HasAssignedStatus(CatalogDocument? item)
    {
        if (item is null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(item.Status))
        {
            return true;
        }

        return item.UnresolvedAscdStatus is null &&
               item.Properties.TryGetValue(ItemStatusNamePropertyKey, out var value) &&
               !string.IsNullOrWhiteSpace(value?.ToString());
    }

    public static void ApplyStatusMetadata(CatalogDocument target, StatusVariantDocument? status)
    {
        target.Status = status?.Name;
        if (status is null)
        {
            target.Properties.Remove(ItemStatusNamePropertyKey);
            target.Properties.Remove(ItemStatusIconGlyphPropertyKey);
            target.Properties.Remove(ItemStatusIconColorPropertyKey);
            target.Properties.Remove(ItemStatusIconTextPropertyKey);
            return;
        }

        target.Properties[ItemStatusNamePropertyKey] = status.Name;
        target.Properties[ItemStatusIconGlyphPropertyKey] = status.IconGlyph;
        target.Properties[ItemStatusIconColorPropertyKey] =
            string.IsNullOrWhiteSpace(status.IconColor) ? "#FFFFFF" : status.IconColor;
        target.Properties[ItemStatusIconTextPropertyKey] = ResolveMenuStatusIconText(status.IconGlyph);
    }

    private static bool IsAssignedStatus(CatalogDocument? item, string? expectedStatusName)
    {
        if (item is null)
        {
            return false;
        }

        var assignedStatusName = !string.IsNullOrWhiteSpace(item.Status)
            ? item.Status
            : item.UnresolvedAscdStatus is null && item.Properties.TryGetValue(ItemStatusNamePropertyKey, out var value)
                ? value?.ToString()
                : null;

        if (string.IsNullOrWhiteSpace(assignedStatusName))
        {
            return expectedStatusName is null;
        }

        if (expectedStatusName is null)
        {
            return true;
        }

        return string.Equals(assignedStatusName, expectedStatusName, StringComparison.OrdinalIgnoreCase);
    }

    private IReadOnlyList<MainMenuItemViewModel> BuildStatusMenuItems()
    {
        var anyStatusAssigned = GetSelectedBrowserItems().Any(HasAssignedStatus);

        var statusItems = new List<MainMenuItemViewModel>
        {
            new()
            {
                Header = LocalizationService.Current.Get(TextKeys.Default),
                Icon = "○",
                Command = ApplyBrowserItemStatusCommand,
                CommandParameter = null,
                IsEnabled = anyStatusAssigned
            }
        };

        statusItems.AddRange(statusVariants
            .Select(variant =>
            {
                var isAssigned = IsAssignedStatus(SelectedBrowserItem, variant.Name);
                return new MainMenuItemViewModel
                {
                    Header = variant.Name,
                    Icon = new StatusMenuIcon(variant.IconGlyph, variant.IconColor),
                    Command = ApplyBrowserItemStatusCommand,
                    CommandParameter = variant.Name,
                    IsEnabled = !isAssigned
                };
            }));

        return statusItems;
    }

    /// <summary>
    /// Builds the Tags context submenu with one tri-state toggle per reusable
    /// tag (checked when all selected entries carry it, partial when only
    /// some do) plus the manager dialog entry.
    /// </summary>
    private IReadOnlyList<MainMenuItemViewModel> BuildTagsMenuItems()
    {
        var items = new List<MainMenuItemViewModel>();
        if (tagService is null)
        {
            items.Add(new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(UiKeys.Tags),
                IsEnabled = false
            });
            return items;
        }

        foreach (var tag in tagService.GetTags())
        {
            var (assigned, total) = GetTagAssignmentCounts(tag.Id);
            var icon = total == 0 || assigned == 0 ? "☐" : assigned == total ? "☑" : "◐";
            items.Add(new MainMenuItemViewModel
            {
                Header = tag.Name,
                Icon = icon,
                Command = ToggleTagForEntriesCommand,
                CommandParameter = tag.Id,
                IsEnabled = total > 0
            });
        }

        if (items.Count > 0)
        {
            items.Add(Separator());
        }

        items.Add(new MainMenuItemViewModel
        {
            Header = LocalizationService.Current.Get(UiKeys.ManageTags),
            Command = OpenTagsDialogCommand
        });
        return items;
    }

    private void RefreshTagsMenuItems()
    {
        var parent = browserContextMenuItems.FirstOrDefault(item => string.Equals(item.Key, "edit_tags", StringComparison.Ordinal));
        parent?.Items = BuildTagsMenuItems();
    }

    private bool IsCollectionMembershipEnabled() =>
        collectionService is not null && GetSelectedBrowserItems().Count > 0;

    /// <summary>
    /// Tri-state collection toggle: when every selected entry already belongs
    /// to the collection it is removed from all of them, otherwise it is added
    /// to the entries missing it. Duplicate memberships are impossible.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsCollectionMembershipEnabled))]
    private void ToggleCollectionForEntries(string? collectionId)
    {
        var targets = GetSelectedBrowserItems();
        var service = collectionService;
        if (service is null || catalogRepository is null || collectionRepository is null
            || targets.Count == 0 || string.IsNullOrWhiteSpace(collectionId))
        {
            return;
        }

        var collection = service.GetRequired(collectionId);
        if (collection.Kind != Documents.Enum.VirtualCollectionKind.Static)
        {
            return;
        }

        var targetIds = targets
            .Select(static target => target.Id)
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (targetIds.Length == 0)
        {
            return;
        }

        var oldIds = service.GetEntryIds(collectionId);
        var memberIds = new HashSet<string>(oldIds, StringComparer.Ordinal);
        var allMember = targetIds.All(memberIds.Contains);
        var affectedCount = allMember
            ? targetIds.Length
            : targetIds.Count(id => !memberIds.Contains(id));
        if (affectedCount == 0)
        {
            return;
        }

        if (allMember)
        {
            service.RemoveEntries(collectionId, targetIds);
        }
        else
        {
            service.AddEntries(collectionId, targetIds);
        }

        undoManager?.RecordCollectionEntriesChanged(
            collectionRepository,
            collectionId,
            oldIds,
            service.GetEntryIds(collectionId));

        ShowTransientStatus(allMember
            ? LocalizationService.Current.Format(TextKeys.CollectionRemovedFrom, collection.Name, affectedCount)
            : LocalizationService.Current.Format(TextKeys.CollectionAddedTo, collection.Name, affectedCount));

        UpdateUndoRedoState();
        MarkCatalogEdited(isUndoRecorded: true);
        RefreshCollectionsMenuItems();
    }

    /// <summary>
    /// Builds the Collections context submenu with one tri-state toggle per
    /// static collection (checked when all selected entries belong, partial
    /// when only some do) plus new-collection and manager entries. Dynamic
    /// collections are listed for navigation but cannot gain members.
    /// </summary>
    private IReadOnlyList<MainMenuItemViewModel> BuildCollectionsMenuItems()
    {
        var items = new List<MainMenuItemViewModel>();
        if (collectionService is null)
        {
            items.Add(new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(UiKeys.Collections),
                IsEnabled = false
            });
            return items;
        }

        foreach (var collection in collectionService.GetCollections())
        {
            if (collection.Kind != Documents.Enum.VirtualCollectionKind.Static)
            {
                items.Add(new MainMenuItemViewModel
                {
                    Header = collection.Name,
                    Command = OpenCollectionsDialogCommand,
                    CommandParameter = collection.Id
                });
                continue;
            }

            var (assigned, total) = GetCollectionAssignmentCounts(collection.Id);
            var icon = total == 0 || assigned == 0 ? "☐" : assigned == total ? "☑" : "◐";
            items.Add(new MainMenuItemViewModel
            {
                Header = collection.Name,
                Icon = icon,
                Command = ToggleCollectionForEntriesCommand,
                CommandParameter = collection.Id,
                IsEnabled = total > 0
            });
        }

        if (items.Count > 0)
        {
            items.Add(Separator());
        }

        items.Add(new MainMenuItemViewModel
        {
            Header = LocalizationService.Current.Get(UiKeys.NewCollection),
            Command = CreateCollectionCommand
        });
        items.Add(new MainMenuItemViewModel
        {
            Header = LocalizationService.Current.Get(UiKeys.ManageCollections),
            Command = OpenCollectionsDialogCommand
        });
        return items;
    }

    private (int Assigned, int Total) GetCollectionAssignmentCounts(string collectionId)
    {
        var targets = GetSelectedBrowserItems();
        if (collectionService is null || targets.Count == 0)
        {
            return (0, 0);
        }

        var memberIds = new HashSet<string>(collectionService.GetEntryIds(collectionId), StringComparer.Ordinal);
        var assigned = targets.Count(target => memberIds.Contains(target.Id));
        return (assigned, targets.Count);
    }

    private void RefreshCollectionsMenuItems()
    {
        var parent = browserContextMenuItems.FirstOrDefault(item => string.Equals(item.Key, "edit_collections", StringComparison.Ordinal));
        parent?.Items = BuildCollectionsMenuItems();
    }

    [RelayCommand]
    private void CreateCollection()
    {
        if (collectionService is null || collectionRepository is null)
        {
            return;
        }

        try
        {
            var created = collectionService.CreateCollectionWithDefaultName(LocalizationService.Current.Get(UiKeys.NewCollection));
            undoManager?.RecordCollectionCreated(collectionRepository, created);
            MarkCatalogEdited(isUndoRecorded: true);
            UpdateUndoRedoState();
            RefreshCollectionsMenuItems();
            ShowTransientStatus(LocalizationService.Current.Format(TextKeys.CollectionCreated, created.Name));
        }
        catch (Exception exception) when (exception is CollectionNameRequiredException
            || exception is CollectionDuplicateNameException)
        {
            StatusText = exception.Message;
        }
    }

    [RelayCommand]
    private void OpenCollectionsDialog(string? collectionId)
    {
        if (collectionService is null || collectionRepository is null || catalogRepository is null)
        {
            return;
        }

        ShowOptions(OptionsDialogViewModel.CollectionsCategoryId, collectionId);
    }

    private bool CanSaveCurrentSearchAsCollection() =>
        collectionService is not null
        && collectionRepository is not null
        && catalogRepository is not null
        && !string.IsNullOrWhiteSpace(QuickFindQuery);

    /// <summary>
    /// Saves the current Quick Find scope and matching criteria as a dynamic collection.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSaveCurrentSearchAsCollection))]
    private void SaveCurrentSearchAsCollection()
    {
        var text = QuickFindQuery.Trim();
        if (collectionService is null || collectionRepository is null || text.Length == 0)
        {
            return;
        }

        var (collection, created) = collectionService.FindOrCreateSavedSearch(
            LocalizationService.Current.Format(TextKeys.SavedSearchCollectionName, text),
            BuildQuickFindCollectionQuery(text));
        if (created)
        {
            undoManager?.RecordCollectionCreated(collectionRepository, collection);
            MarkCatalogEdited(isUndoRecorded: true);
            UpdateUndoRedoState();
            RefreshCollectionsMenuItems();
        }

        ShowTransientStatus(LocalizationService.Current.Format(
            created ? TextKeys.CollectionSavedSearchCreated : TextKeys.CollectionSavedSearchOpened, collection.Name));
        ShowOptions(OptionsDialogViewModel.CollectionsCategoryId, collection.Id);
    }

    private AdvancedCatalogQuery BuildQuickFindCollectionQuery(string text)
    {
        var nameQuery = BuildNameContainsQuery(text);
        if (!SearchWholeCatalog)
        {
            return nameQuery with
            {
                Scope = new CatalogQueryScope
                {
                    RootId = SelectedTreeNode?.Key ?? "library",
                    IncludeDescendants = false,
                    ImmediateChildrenOnly = true
                }
            };
        }

        return nameQuery with
        {
            SortKey = AdvancedFindSortKey.FullPath,
            Root = new CatalogQueryGroup
            {
                Predicates =
                [
                    new AdvancedCatalogPredicate
                    {
                        Field = AdvancedCatalogField.QuickFind,
                        Operator = AdvancedCatalogOperator.Contains,
                        Value = text
                    }
                ]
            }
        };
    }

    internal static AdvancedCatalogQuery BuildNameContainsQuery(string text) => new()
    {
        SortKey = AdvancedFindSortKey.Name,
        Root = new CatalogQueryGroup
        {
            Combination = CatalogQueryCombination.All,
            Predicates =
            [
                new AdvancedCatalogPredicate
                {
                    Field = AdvancedCatalogField.Name,
                    Operator = AdvancedCatalogOperator.Contains,
                    Value = text
                }
            ]
        }
    };

    private CollectionsDialogViewModel? CreateCollectionsViewModel()
    {
        if (collectionService is null || collectionRepository is null || catalogRepository is null)
        {
            return null;
        }

        return new CollectionsDialogViewModel(
            collectionService,
            undoManager,
            catalogRepository,
            collectionRepository,
            selectedEntryIdsProvider: () => GetSelectedBrowserItems()
                .Select(static item => item.Id)
                .Where(static id => !string.IsNullOrWhiteSpace(id))
                .ToList(),
            onChanged: () =>
            {
                MarkCatalogEdited(isUndoRecorded: true);
                UpdateUndoRedoState();
                RefreshCollectionsMenuItems();
                RefreshBrowserItemsForSelection();
            },
            navigate: NavigateToDocument);
    }

    private IReadOnlyList<CatalogDocument> GetSelectedBrowserItems()
    {
        var validBrowserItems = BrowserItems;
        if (validBrowserItems.Count == 0)
        {
            return [];
        }

        var validIds = new HashSet<string>(
            validBrowserItems.Select(static item => item.Id).Where(static id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.Ordinal);

        var validNames = new HashSet<string>(
            validBrowserItems.Select(static item => item.Name),
            StringComparer.OrdinalIgnoreCase);

        if (SelectedBrowserItems.Count > 0)
        {
            var selected = SelectedBrowserItems
                .OfType<CatalogDocument>()
                .Where(item => validIds.Contains(item.Id) || validNames.Contains(item.Name))
                .ToArray();

            if (selected.Length > 0)
            {
                return selected;
            }
        }

        if (SelectedBrowserItem is not null &&
            (validIds.Contains(SelectedBrowserItem.Id) || validNames.Contains(SelectedBrowserItem.Name)))
        {
            return [SelectedBrowserItem];
        }

        return [];
    }

    private static bool IsStatusApplicableToItem(StatusVariantDocument status, CatalogDocument item)
    {
        return IsStatusApplicableToType(status, item.Type);
    }

    private static bool IsStatusApplicableToType(StatusVariantDocument status, CatalogDocumentType itemType)
    {
        if (status.ItemTypes is { Count: > 0 })
        {
            return status.ItemTypes.Contains(itemType);
        }

        return true;
    }

    private static string ResolveMenuStatusIconText(string iconGlyphKey) => iconGlyphKey;
}


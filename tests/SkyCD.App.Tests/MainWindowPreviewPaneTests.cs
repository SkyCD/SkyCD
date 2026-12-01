using System;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.UI.Controls.Preview;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class MainWindowPreviewPaneTests
{
    private const string MediaRootId = "media-root";
    private const string TrackId = "file-track-1";

    private static readonly CatalogDocument[] Catalog =
    [
        new() { Id = MediaRootId, Name = "Mixtape", Type = CatalogDocumentType.Media },
        new()
        {
            Id = TrackId,
            ParentId = MediaRootId,
            Name = "track.mp3",
            Type = CatalogDocumentType.File,
            Size = 64
        },
        new()
        {
            Id = "file-plain-1",
            ParentId = MediaRootId,
            Name = "readme.txt",
            Type = CatalogDocumentType.File,
            Size = 12
        }
    ];

    [Fact]
    public void Properties_WithoutPreviewContent_HidesPreviewTab()
    {
        using var store = MediaCacheStore.Create();
        SaveMetadataRecord(store, TrackId);
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog(Catalog, mediaCacheStore: store);
        viewModel.SelectedTreeNode = viewModel.TreeNodes.Single(node => node.Key == MediaRootId);
        viewModel.SelectedBrowserItem = Catalog.Single(document => document.Id == TrackId);
        EntryPreviewViewModel? requestedPreview = null;
        viewModel.PropertiesRequested += (_, args) => requestedPreview = args.Dialog.Preview;

        Assert.True(viewModel.OpenPropertiesCommand.CanExecute(null));
        viewModel.OpenPropertiesCommand.Execute(null);

        using var preview = Assert.IsType<EntryPreviewViewModel>(requestedPreview);
        Assert.Equal(MediaPreviewState.Ready, preview.State);
        Assert.False(preview.HasPreview);
    }

    [Fact]
    public async Task FindDialog_SearchesCapturedMetadataThroughTheGenericFieldProvider()
    {
        using var store = MediaCacheStore.Create();
        SaveMetadataRecord(store, TrackId);

        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog(Catalog, mediaCacheStore: store);
        using var find = viewModel.CreateCatalogFindDialogViewModel();

        find.Query = "captured comment";
        await find.SearchCommand.ExecuteAsync(null);

        var match = Assert.Single(find.Results);
        Assert.Equal(TrackId, match.Document.Id);
        Assert.Equal("Comments", match.MatchedField);
    }

    [Fact]
    public void BrowserThumbnailProvider_IsAlwaysAvailableToTheList()
    {
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog(Catalog);

        Assert.NotNull(viewModel.BrowserThumbnailProvider);
        Assert.IsType<MediaCacheThumbnailProvider>(viewModel.BrowserThumbnailProvider);
    }

    [Fact]
    public void Selection_ResolvesSynchronously_SoNoQueryCanOutliveTheStore()
    {
        using var store = MediaCacheStore.Create();
        SaveMetadataRecord(store, TrackId);
        using var preview = new EntryPreviewViewModel(new MediaPreviewResolver(store));

        // Show is fire-and-forget from the UI thread. The store read has to be finished when it returns,
        // otherwise a background query can still be running after the catalog database is closed.
        preview.Show(Catalog.Single(document => document.Id == TrackId));

        Assert.NotEqual(MediaPreviewState.Loading, preview.State);
        Assert.Equal(TrackId, preview.CurrentSnapshot?.EntryId);
    }

    [Fact]
    public void EntryWithoutCacheRecords_ResolvesSynchronously()
    {
        using var store = MediaCacheStore.Create();
        using var preview = new EntryPreviewViewModel(new MediaPreviewResolver(store));

        preview.Show(Catalog.Single(document => document.Id == "file-plain-1"));

        Assert.Equal(MediaPreviewState.Unavailable, preview.State);
        Assert.NotNull(preview.CurrentSnapshot);
    }

    [Fact]
    public async Task ThumbnailRequests_ResolveSynchronouslyAgainstTheStore()
    {
        using var store = MediaCacheStore.Create();
        SaveMetadataRecord(store, TrackId);
        var resolver = new MediaPreviewResolver(store);
        using var images = new MediaPreviewImageService(resolver);
        var provider = new MediaCacheThumbnailProvider(resolver, images);

        var request = provider.GetThumbnailAsync(Catalog.Single(document => document.Id == TrackId), default);

        // Already completed means the store was read on this thread and nothing is queued against it.
        Assert.True(request.IsCompleted);
        Assert.Null(await request);
    }

    private static void SaveMetadataRecord(IMediaCacheStore store, string entryId)
    {
        var fingerprint = $"fingerprint-{entryId}";
        var record = new MediaCacheRecord
        {
            Id = MediaCacheRecord.CreateId(fingerprint, "plugin.audio", "1.0.0", "Metadata", "fake.audio", 1),
            EntryId = entryId,
            Fingerprint = fingerprint,
            PluginId = "plugin.audio",
            PluginVersion = "1.0.0",
            Capability = "Metadata",
            SchemaId = "fake.audio",
            SchemaVersion = 1,
            State = MediaCacheRecordState.Captured,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            LastUsedAtUtc = DateTimeOffset.UtcNow,
            SourceLength = 64,
            Metadata = [new MediaMetadataValueRecord { Key = "Comments", Type = MediaMetadataType.Text, Text = "captured comment" }],
            SchemaFields = [new MediaMetadataFieldRecord { Key = "Comments", Type = MediaMetadataType.Text }]
        }.WithRecalculatedSizes();

        store.Save(new MediaCachePayload(record));
    }
}

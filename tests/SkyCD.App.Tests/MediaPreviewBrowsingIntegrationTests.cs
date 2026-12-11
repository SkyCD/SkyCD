using KnownPropertyKeys = SkyCD.SDK.Capabilities.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.Search;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Host.Media;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.Preview;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Covers the catalog browser's offline preview and typed-metadata surface: what it shows for each stored
/// record state, that browsing never reconnects media or re-runs a decoder, that rapid selection settles on
/// the last entry, and that captured fields reach advanced search without media-specific parsing.
/// </summary>
public sealed class MediaPreviewBrowsingIntegrationTests : IDisposable
{
    private const string MediaRootId = "media-root";
    private const string TrackEntryId = "file-track-1";
    private const string NotesEntryId = "file-notes-1";

    private static readonly byte[] PreviewBytes = [9, 8, 7, 6];

    private readonly AppDataSandbox sandbox = new();

    public void Dispose() => sandbox.Dispose();

    [Fact]
    public async Task CapturedPreviewAndFields_AreBrowsable_WithoutSourceOrPlugins()
    {
        var entry = AudioEntry();

        using (var database = OpenDatabase())
        {
            var catalog = CreateCatalogRepository(database);
            catalog.Save(MediaRootId, MediaRoot());
            catalog.Save(entry.Id, entry);

            using var store = MediaCacheStore.Create(database);
            await CaptureAsync(store, entry, catalog);
        }

        // Reopened catalog: the media is gone, no plugin is registered, and nothing may be decoded again.
        using (var database = OpenDatabase())
        {
            var catalog = CreateCatalogRepository(database);
            using var store = MediaCacheStore.Create(database);
            var resolver = new MediaPreviewResolver(store);
            var reopenedEntry = catalog.GetAll().Single(document => document.Id == TrackEntryId);

            var snapshot = resolver.Resolve(reopenedEntry);

            Assert.Equal(MediaPreviewState.Ready, snapshot.State);
            Assert.Equal(PreviewPayloadKind.Image, snapshot.PayloadKind);
            Assert.Equal("plugin.preview", snapshot.ProviderId);
            Assert.True(resolver.TryReadPayload(snapshot, out var payload));
            Assert.Equal(PreviewBytes, payload);

            var comments = snapshot.Fields.Single(field => field.Key == "Comments");
            Assert.Equal("captured comment", comments.Value);
            var bitrate = snapshot.Fields.Single(field => field.Key == KnownPropertyKeys.Bitrate);
            Assert.Equal(320_000L, bitrate.Value);
            Assert.Null(bitrate.Unit);
            Assert.DoesNotContain(snapshot.Fields, field => field.IsFromStaleRecord);
        }
    }

    [Fact]
    public void NumericMetadataUsesTheAppsUnitsForKnownKeys()
    {
        var culture = LocalizationService.Current.CurrentCulture;
        Assert.Equal(192.5.ToString("0.###", culture) + " kbps",
            MediaMetadataValueFormatter.FormatProperty(KnownPropertyKeys.Bitrate, 192_500L, CachedMetadataType.Integer));
        Assert.Equal(48_000L.ToString("N0", culture) + " Hz",
            MediaMetadataValueFormatter.FormatProperty(KnownPropertyKeys.SampleRate, 48_000L, CachedMetadataType.Integer));
        Assert.Equal("f/" + 2.8.ToString("0.###", culture),
            MediaMetadataValueFormatter.FormatProperty(KnownPropertyKeys.Aperture, 2.8, CachedMetadataType.Number));
        Assert.Equal(2.5.ToString("0.###", culture) + " ms",
            MediaMetadataValueFormatter.FormatProperty(KnownPropertyKeys.ExposureTime, 0.0025, CachedMetadataType.Number));
        Assert.Equal("42", MediaMetadataValueFormatter.FormatProperty("plugin_count", 42L, CachedMetadataType.Integer));
    }

    [Fact]
    public async Task PreviewViewModel_ShowsCapturedFieldsAsLocalizedRows_WithoutDecoding()
    {
        var entry = AudioEntry();
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        catalog.Save(MediaRootId, MediaRoot());
        catalog.Save(entry.Id, entry);

        using var store = MediaCacheStore.Create(database);
        await CaptureAsync(store, entry, catalog);

        using var images = new MediaPreviewImageService(new MediaPreviewResolver(store));
        using var preview = new EntryPreviewViewModel(new MediaPreviewResolver(store), images: null);

        await preview.ShowAsync(entry);

        Assert.Equal(MediaPreviewState.Ready, preview.State);
        Assert.Equal(entry.Name, preview.EntryName);
        Assert.Equal(LocalizationService.Current.Get(PreviewKeys.StateReady), preview.StatusText);

        var bitrate = preview.Fields.Single(row => row.Label == "Bitrate");
        Assert.Contains("320", bitrate.Value, StringComparison.Ordinal);
        Assert.Contains("kbps", bitrate.Value, StringComparison.Ordinal);
        Assert.False(bitrate.IsUserEdited);
        Assert.Null(bitrate.Hint);
    }

    [Fact]
    public async Task UserAnnotation_WinsOverCapturedValue_AndKeepsTheCapturedValueVisible()
    {
        var entry = AudioEntry();
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        catalog.Save(MediaRootId, MediaRoot());
        catalog.Save(entry.Id, entry);

        using var store = MediaCacheStore.Create(database);
        await CaptureAsync(store, entry, catalog);

        var annotated = WithProperty(entry, "Comments", "my own note");
        catalog.Save(annotated.Id, annotated);

        var resolver = new MediaPreviewResolver(store);
        var snapshot = resolver.Resolve(catalog.GetAll().Single(document => document.Id == TrackEntryId));
        var comments = snapshot.Fields.Single(field => field.Key == "Comments");

        Assert.Equal(MediaMetadataOrigin.UserEdited, comments.Origin);
        Assert.Equal("my own note", comments.Value);
        Assert.Equal("captured comment", comments.CapturedValue);

        using var preview = new EntryPreviewViewModel(resolver);
        await preview.ShowAsync(catalog.GetAll().Single(document => document.Id == TrackEntryId));

        var row = preview.Fields.Single(field => field.Label == "Comments");
        Assert.Equal("my own note", row.Value);
        Assert.True(row.IsUserEdited);
        Assert.Contains("captured comment", row.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void StaleRecord_StaysBrowsableOffline_AndIsReportedAsOutOfDate()
    {
        var entry = AudioEntry();
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database);
        SaveArtifactRecord(store, entry.Id, MediaCacheRecordState.Stale, "plugin.preview", "0.9.0");

        var resolver = new MediaPreviewResolver(store);
        var snapshot = resolver.Resolve(entry);

        Assert.Equal(MediaPreviewState.Stale, snapshot.State);
        Assert.Equal(PreviewPayloadKind.Image, snapshot.PayloadKind);
        Assert.True(snapshot.IsStale);
        Assert.True(resolver.TryReadPayload(snapshot, out var payload));
        Assert.Equal(PreviewBytes, payload);
    }

    [Fact]
    public void MissingArtifactBytes_ReportMissingState_InsteadOfFailingNavigation()
    {
        var entry = AudioEntry();
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database);
        SaveArtifactRecord(store, entry.Id, MediaCacheRecordState.Missing, "plugin.preview", "1.0.0");

        var resolver = new MediaPreviewResolver(store);
        var snapshot = resolver.Resolve(entry);

        Assert.Equal(MediaPreviewState.MissingArtifact, snapshot.State);
        Assert.Equal(PreviewPayloadKind.None, snapshot.PayloadKind);
        Assert.False(resolver.TryReadPayload(snapshot, out _));
    }

    [Fact]
    public void UnsupportedEntry_ReportsUnsupportedState()
    {
        var entry = AudioEntry();
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database);
        var fingerprint = MediaSourceFingerprint.ForCatalogEntry(entry, [MediaRoot(), entry]);
        store.Save(new MediaCachePayload(new MediaCacheRecord
        {
            Id = MediaCacheRecord.CreateUnsupportedId(fingerprint),
            EntryId = entry.Id,
            Fingerprint = fingerprint,
            PluginId = MediaCacheRecord.HostPluginId,
            Capability = MediaCacheRecord.UnsupportedCapability,
            State = MediaCacheRecordState.Unsupported,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            LastUsedAtUtc = DateTimeOffset.UtcNow
        }));

        var snapshot = new MediaPreviewResolver(store).Resolve(entry);

        Assert.Equal(MediaPreviewState.Unsupported, snapshot.State);
        Assert.False(snapshot.HasPayload);
    }

    [Fact]
    public async Task FailedExtraction_ReportsFailedStateWithSanitizedReason()
    {
        var entry = AudioEntry();
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database);
        var fingerprint = MediaSourceFingerprint.ForCatalogEntry(entry, [MediaRoot(), entry]);
        store.Save(new MediaCachePayload(new MediaCacheRecord
        {
            Id = MediaCacheRecord.CreateId(fingerprint, "plugin.audio", "1.0.0", "Metadata", "fake.audio", 1),
            EntryId = entry.Id,
            Fingerprint = fingerprint,
            PluginId = "plugin.audio",
            PluginVersion = "1.0.0",
            Capability = "Metadata",
            SchemaId = "fake.audio",
            SchemaVersion = 1,
            State = MediaCacheRecordState.Failed,
            FailureReason = "failed",
            CapturedAtUtc = DateTimeOffset.UtcNow,
            LastUsedAtUtc = DateTimeOffset.UtcNow
        }));

        var resolver = new MediaPreviewResolver(store);
        var snapshot = resolver.Resolve(entry);

        Assert.Equal(MediaPreviewState.Failed, snapshot.State);
        Assert.Equal("failed", snapshot.FailureReason);

        using var preview = new EntryPreviewViewModel(resolver);
        await preview.ShowAsync(entry);

        Assert.Equal(MediaPreviewState.Failed, preview.State);
        Assert.Equal(LocalizationService.Current.Get(PreviewKeys.StateFailed), preview.StatusText);
        Assert.Equal(LocalizationService.Current.Get(PreviewKeys.PreviewFailed), preview.StateMessage);
    }

    [Fact]
    public void EntryWithoutCapturedResults_ReportsUnavailable()
    {
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database);

        var snapshot = new MediaPreviewResolver(store).Resolve(AudioEntry());

        Assert.Equal(MediaPreviewState.Unavailable, snapshot.State);
        Assert.False(snapshot.HasFields);
        Assert.False(snapshot.HasPayload);
    }

    [Fact]
    public void NoSelection_ResolvesToTheNoSelectionState()
    {
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database);
        var resolver = new MediaPreviewResolver(store);

        Assert.Equal(MediaPreviewState.NoSelection, resolver.Resolve(null).State);
        Assert.Equal(EntryPreviewSnapshot.NoSelection, resolver.Resolve(new CatalogDocument { Id = " " }));
    }

    [Fact]
    public void OversizedArtifact_IsReportedInsteadOfDecoded()
    {
        var entry = AudioEntry();
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database, new MediaCacheRetentionPolicy(MaxArtifactBytesPerRecord: 64));
        SaveArtifactRecord(store, entry.Id, MediaCacheRecordState.Captured, "plugin.preview", "1.0.0");

        var resolver = new MediaPreviewResolver(store, new MediaPreviewDisplayPolicy(MaxDecodedArtifactBytes: 2));
        var snapshot = resolver.Resolve(entry);

        Assert.Equal(MediaPreviewState.TooLarge, snapshot.State);
        Assert.Equal(PreviewPayloadKind.None, snapshot.PayloadKind);
    }

    [Fact]
    public void TextArtifact_IsDecodedAsBoundedText()
    {
        var entry = NotesEntry();
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database);
        var body = Encoding.UTF8.GetBytes("line one\nline two\nline three");
        SaveArtifactRecord(store, entry.Id, MediaCacheRecordState.Captured, "plugin.text", "1.0.0",
            contentType: "text/plain", bytes: body);

        var resolver = new MediaPreviewResolver(store, new MediaPreviewDisplayPolicy(MaxTextPreviewCharacters: 8));
        var snapshot = resolver.Resolve(entry);

        Assert.Equal(PreviewPayloadKind.Text, snapshot.PayloadKind);
        Assert.Equal("line one", snapshot.TextPreview);
        Assert.True(snapshot.IsTextPreviewTruncated);
    }

    [Fact]
    public void Properties_ShowsPreviewForSelectedFileWithStoredText()
    {
        var entry = NotesEntry();
        using var store = MediaCacheStore.Create();
        SaveArtifactRecord(store, entry.Id, MediaCacheRecordState.Captured, "plugin.text", "1.0.0",
            "text/plain", Encoding.UTF8.GetBytes("readable excerpt"));
        var root = new CatalogDocument { Id = MediaRootId, Name = "Disk", Type = CatalogDocumentType.Media };
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([root, entry], mediaCacheStore: store);
        viewModel.SelectedTreeNode = viewModel.TreeNodes.Single(node => node.Key == MediaRootId);
        viewModel.SelectedBrowserItem = entry;
        EntryPreviewViewModel? requestedPreview = null;
        viewModel.PropertiesRequested += (_, args) => requestedPreview = args.Dialog.Preview;

        viewModel.OpenPropertiesCommand.Execute(null);

        using var preview = Assert.IsType<EntryPreviewViewModel>(requestedPreview);
        Assert.True(preview.HasPreview);
        Assert.Equal("readable excerpt", preview.PreviewText);
    }

    [Fact]
    public void TextAndImageArtifacts_ResolveTheExcerptForThePane_AndTheImageForTheList()
    {
        var entry = NotesEntry();
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database);
        var body = Encoding.UTF8.GetBytes("readable excerpt");
        var png = SmallPngBytes();
        SaveArtifactRecord(store, entry.Id, MediaCacheRecordState.Captured, "plugin.text", "1.0.0",
        [
            new MediaPreviewArtifact("text/plain", body),
            new MediaPreviewArtifact("image/png", png)
        ]);

        var resolver = new MediaPreviewResolver(store);

        // The pane keeps the readable excerpt even though the capture also published a page image.
        var paneSnapshot = resolver.Resolve(entry);
        Assert.Equal(PreviewPayloadKind.Text, paneSnapshot.PayloadKind);
        Assert.Equal("readable excerpt", paneSnapshot.TextPreview);
        Assert.Equal("text/plain", paneSnapshot.Artifact!.ContentType);

        // The list thumbnail comes from the image artifact of the same capture.
        var thumbnail = resolver.ResolveThumbnail(entry);
        Assert.NotNull(thumbnail);
        Assert.Equal(PreviewPayloadKind.Image, thumbnail!.PayloadKind);
        Assert.Equal("image/png", thumbnail.Artifact!.ContentType);
        Assert.True(resolver.TryReadPayload(thumbnail, out var thumbnailBytes));
        Assert.Equal(png, thumbnailBytes);
    }

    [Fact]
    public void MarkdownPage_WinsTheListThumbnail_WhileTheTextExcerptStaysInThePane()
    {
        var entry = NotesEntry();
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database);
        var excerpt = Encoding.UTF8.GetBytes("readable markdown excerpt");
        var page = SmallPngBytes();

        // Both plugins claim .md: the text plugin publishes text/plain plus its own page at the default
        // priority, the Markdown plugin publishes a page at a higher priority.
        SaveArtifactRecord(store, entry.Id, MediaCacheRecordState.Captured, "SkyCD.Plugin.Text", "1.0.0",
        [
            new MediaPreviewArtifact("text/plain", excerpt),
            new MediaPreviewArtifact("image/png", page)
        ], priority: 0);
        SaveArtifactRecord(store, entry.Id, MediaCacheRecordState.Captured, "SkyCD.Plugin.Markdown.Metadata",
            "1.0.0", [new MediaPreviewArtifact("image/png", page)], priority: 10);

        var resolver = new MediaPreviewResolver(store);

        var pane = resolver.Resolve(entry);
        Assert.Equal(PreviewPayloadKind.Text, pane.PayloadKind);
        Assert.Equal("SkyCD.Plugin.Text", pane.ProviderId);
        Assert.Equal("readable markdown excerpt", pane.TextPreview);

        var thumbnail = resolver.ResolveThumbnail(entry);
        Assert.NotNull(thumbnail);
        Assert.Equal(PreviewPayloadKind.Image, thumbnail!.PayloadKind);
        Assert.Equal("SkyCD.Plugin.Markdown.Metadata", thumbnail.ProviderId);
        Assert.Equal("image/png", thumbnail.Artifact!.ContentType);
    }

    [Fact]
    public void ImageOnlyRecord_ResolvesTheSameArtifactForThePaneAndTheList()
    {
        var entry = AudioEntry();
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database);
        SaveArtifactRecord(store, entry.Id, MediaCacheRecordState.Captured, "plugin.preview", "1.0.0");

        var resolver = new MediaPreviewResolver(store);
        var paneSnapshot = resolver.Resolve(entry);
        var thumbnail = resolver.ResolveThumbnail(entry);

        Assert.Equal(PreviewPayloadKind.Image, paneSnapshot.PayloadKind);
        Assert.NotNull(thumbnail);
        Assert.Equal(PreviewPayloadKind.Image, thumbnail!.PayloadKind);
        Assert.Equal(paneSnapshot.RecordId, thumbnail.RecordId);
        Assert.Equal(paneSnapshot.Artifact!.Key, thumbnail.Artifact!.Key);
    }

    [Fact]
    public void MetadataOnlyEntry_HasNoListThumbnail()
    {
        var entry = AudioEntry();
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database);
        var fingerprint = MediaSourceFingerprint.ForCatalogEntry(entry, [MediaRoot(), entry]);
        store.Save(new MediaCachePayload(new MediaCacheRecord
        {
            Id = MediaCacheRecord.CreateId(fingerprint, "plugin.audio", "1.0.0", "Metadata", "fake.audio", 1),
            EntryId = entry.Id,
            Fingerprint = fingerprint,
            PluginId = "plugin.audio",
            PluginVersion = "1.0.0",
            Capability = "Metadata",
            SchemaId = "fake.audio",
            SchemaVersion = 1,
            State = MediaCacheRecordState.Captured,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            LastUsedAtUtc = DateTimeOffset.UtcNow,
            Metadata = [new MediaMetadataValueRecord { Key = "Comments", Type = CachedMetadataType.Text, Text = "note" }],
            SchemaFields = [new MediaMetadataFieldRecord { Key = "Comments", Type = CachedMetadataType.Text }]
        }.WithRecalculatedSizes()));

        var resolver = new MediaPreviewResolver(store);

        Assert.Equal(MediaPreviewState.Ready, resolver.Resolve(entry).State);
        Assert.Null(resolver.ResolveThumbnail(entry));
        Assert.Null(resolver.ResolveThumbnail(null));
    }

    [Fact]
    public void MissingArtifact_IsNotUsedAsTheListThumbnail()
    {
        var entry = AudioEntry();
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database);
        SaveArtifactRecord(store, entry.Id, MediaCacheRecordState.Missing, "plugin.preview", "1.0.0");

        Assert.Null(new MediaPreviewResolver(store).ResolveThumbnail(entry));
    }

    [Fact]
    public async Task RapidSelection_KeepsOnlyTheLastEntry()
    {
        var entries = Enumerable.Range(0, 25)
            .Select(index => new CatalogDocument
            {
                Id = $"file-{index:D3}",
                Name = $"track-{index:D3}.mp3",
                ParentId = MediaRootId,
                Type = CatalogDocumentType.File,
                Size = 64
            })
            .ToArray();

        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        catalog.Save(MediaRootId, MediaRoot());
        foreach (var entry in entries)
        {
            catalog.Save(entry.Id, entry);
        }

        using var store = MediaCacheStore.Create(database);
        foreach (var entry in entries)
        {
            SaveArtifactRecord(store, entry.Id, MediaCacheRecordState.Captured, "plugin.preview", "1.0.0");
        }

        using var preview = new EntryPreviewViewModel(new MediaPreviewResolver(store));

        // Fire every selection without awaiting, exactly as a fast arrow-key walk through the browser does.
        foreach (var entry in entries)
        {
            preview.Show(entry);
        }

        var last = entries[^1];
        await preview.ShowAsync(last);

        Assert.Equal(last.Id, preview.CurrentSnapshot?.EntryId);
        Assert.Equal(last.Name, preview.EntryName);
        Assert.Equal(MediaPreviewState.Ready, preview.State);
    }

    [Fact]
    public async Task Search_MatchesMetadataFromEachSourceAndKeepsProviderPrecedence()
    {
        var entry = new CatalogDocument { Id = "archive", Name = "archive.zip", Type = CatalogDocumentType.File };
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database);
        var scope = MediaSourceFingerprint.ForCatalogEntry(entry);
        var firstFingerprint = MediaSourceFingerprint.Create(scope, "red.txt", 3, null);
        var secondFingerprint = MediaSourceFingerprint.Create(scope, "blue.txt", 4, null);
        SaveTitle(firstFingerprint, "plugin.preferred", "Crimson Chapter", priority: 2);
        SaveTitle(firstFingerprint, "plugin.fallback", "Superseded Title", priority: 1);
        SaveTitle(secondFingerprint, "plugin.preferred", "Azure Chapter", priority: 2);
        SaveTitle(scope, "plugin.preferred", "Stale Title", priority: 2, state: MediaCacheRecordState.Stale);

        var provider = new MediaCacheSearchFieldProvider(store);
        var lookup = provider.OpenLookup();
        Assert.Equal(["Azure Chapter", "Crimson Chapter"],
            lookup(entry).Select(field => field.Value).OrderBy(value => value, StringComparer.Ordinal));

        using var browser = MainWindowViewModel.CreateForInMemoryCatalog([entry], mediaCacheStore: store);
        using var advanced = browser.CreateAdvancedCatalogFindDialogViewModel();
        var filter = new AdvancedCatalogFilterRowViewModel
        {
            SelectedField = AdvancedCatalogField.Metadata,
            SelectedOperator = AdvancedCatalogOperator.Equals,
            Key = "Title"
        };
        advanced.Filters.Add(filter);
        foreach (var title in new[] { "Crimson Chapter", "Azure Chapter" })
        {
            Assert.Equal(entry.Id, Assert.Single(CatalogFindService.Search([entry], title, provider)).Document.Id);
            filter.ValueText = title;
            await advanced.SearchAsync();
            Assert.Equal(entry.Id, Assert.Single(advanced.Results).Document.Id);
        }

        Assert.Empty(CatalogFindService.Search([entry], "Superseded Title", provider));
        filter.ValueText = "Superseded Title";
        await advanced.SearchAsync();
        Assert.Empty(advanced.Results);

        var annotated = WithProperty(entry, "Title", "Edited Title");
        Assert.Equal("Edited Title", Assert.Single(lookup(annotated)).Value);

        void SaveTitle(string fingerprint, string pluginId, string title, int priority,
            MediaCacheRecordState state = MediaCacheRecordState.Captured) =>
            store.Save(new MediaCachePayload(new MediaCacheRecord
            {
                Id = MediaCacheRecord.CreateId(fingerprint, pluginId, "1.0", "Metadata", null, 0),
                EntryId = entry.Id,
                Fingerprint = fingerprint,
                PluginId = pluginId,
                PluginVersion = "1.0",
                Capability = "Metadata",
                Priority = priority,
                State = state,
                Metadata = [new MediaMetadataValueRecord { Key = "Title", Type = CachedMetadataType.Text, Text = title }]
            }.WithRecalculatedSizes()));
    }

    [Fact]
    public async Task Search_MatchesCapturedFields_WithoutMediaSpecificParsing()
    {
        var entry = AudioEntry();
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        catalog.Save(MediaRootId, MediaRoot());
        catalog.Save(entry.Id, entry);
        catalog.Save(NotesEntryId, NotesEntry());

        using var store = MediaCacheStore.Create(database);
        await CaptureAsync(store, entry, catalog);

        var provider = new MediaCacheSearchFieldProvider(store);
        var documents = catalog.GetAll();

        var byFieldValue = CatalogFindService.Search(documents, "captured comment", provider);
        var matched = Assert.Single(byFieldValue);
        Assert.Equal(TrackEntryId, matched.Document.Id);
        Assert.Equal("Comments", matched.MatchedField);
        Assert.True(matched.HasMatchedField);

        // The same query finds nothing without the provider, proving the match came from stored metadata.
        Assert.Empty(CatalogFindService.Search(documents, "captured comment"));

        // Path matching keeps working unchanged.
        Assert.Equal(3, CatalogFindService.Search(documents, "Mixtape", provider).Count);

        using var browser = MainWindowViewModel.CreateForInMemoryCatalog(documents, mediaCacheStore: store);
        browser.FindCatalogCommand.Execute(null);
        browser.SearchWholeCatalog = true;
        browser.QuickFindQuery = "CAPTURED COMMENT";
        using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (browser.QuickFindResults.Count == 0)
        {
            await Task.Delay(10, timeout.Token);
        }

        var quickMatch = Assert.Single(browser.QuickFindResults);
        Assert.Equal(TrackEntryId, quickMatch.Document.Id);
        Assert.Equal("Comments", quickMatch.MatchedField);
        Assert.False(browser.IsDirtyDocument);
    }

    [Fact]
    public async Task BrowsingCachedEntries_NeverOpensTheOriginalSource()
    {
        var entry = AudioEntry();
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        catalog.Save(MediaRootId, MediaRoot());
        catalog.Save(entry.Id, entry);

        using var store = MediaCacheStore.Create(database);
        await CaptureAsync(store, entry, catalog);

        // The catalog points at a path that does not exist; browsing must not care.
        var disconnected = WithProperty(entry, KnownPropertyKeys.FullName, Path.Combine(sandbox.DatabaseDirectory, "gone", "track.mp3"));
        Assert.False(File.Exists(disconnected.Properties[KnownPropertyKeys.FullName]!.ToString()));

        var snapshot = new MediaPreviewResolver(store).Resolve(disconnected);

        Assert.Equal(MediaPreviewState.Ready, snapshot.State);
        Assert.Equal(PreviewPayloadKind.Image, snapshot.PayloadKind);
    }

    private static byte[] SmallPngBytes() =>
        File.ReadAllBytes(Path.Combine(FindRepoRoot(), "src", "SkyCD.App", "Assets", "new.png"));

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "SkyCD.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root.");
    }

    private static async Task CaptureAsync(
        IMediaCacheStore store,
        CatalogDocument entry,
        CatalogDocumentRepository catalog)
    {
        var scheduler = CreateScheduler(store);

        var outcome = await scheduler.ProcessAsync(
            MediaExtractionRequest.ForCatalogEntry(entry, OpenSource, catalog.GetAll()));

        Assert.True(outcome.Published);
        Assert.All(outcome.Records, record => Assert.Equal(MediaCacheRecordState.Captured, record.State));
    }

    private static MediaExtractionScheduler CreateScheduler(IMediaCacheStore store) =>
        new(new MediaExtensionManager(new MediaProvider[]
        {
            new("plugin.audio", "1.0.0", new FakeAudioMetadataCapability()),
            new("plugin.preview", "1.0.0", new FakePreviewCapability())
        }), store);

    private static Task<Stream> OpenSource(CancellationToken cancellationToken) =>
        Task.FromResult<Stream>(new MemoryStream(new byte[64]));

    private Database OpenDatabase() =>
        new("preview-browsing-tests", new DatabaseConfiguration { Directory = sandbox.DatabaseDirectory });

    private static CatalogDocumentRepository CreateCatalogRepository(Database database)
    {
        var collection = database.GetCollection("catalog", Collection.DefaultScopeName)
                         ?? database.CreateCollection("catalog", Collection.DefaultScopeName);

        var repository = new CatalogDocumentRepository();
        repository.Initialize(typeof(CatalogDocument), "catalog", collection);
        return repository;
    }

    private static CatalogDocument MediaRoot() => new()
    {
        Id = MediaRootId,
        Name = "Mixtape",
        ParentId = "library",
        Type = CatalogDocumentType.Media
    };

    private static CatalogDocument AudioEntry() => new()
    {
        Id = TrackEntryId,
        Name = "track.mp3",
        ParentId = MediaRootId,
        Type = CatalogDocumentType.File,
        Size = 64,
        Properties = new PropertiesCollection
        {
            [KnownPropertyKeys.FullName] = @"D:\Music\Mixtape\track.mp3",
            [KnownPropertyKeys.LastWriteTime] = new DateTimeOffset(2024, 3, 1, 12, 0, 0, TimeSpan.Zero).ToString("O")
        }
    };

    private static CatalogDocument NotesEntry() => new()
    {
        Id = NotesEntryId,
        Name = "notes.txt",
        ParentId = MediaRootId,
        Type = CatalogDocumentType.File,
        Size = 28
    };

    private static CatalogDocument WithProperty(CatalogDocument source, string key, object value)
    {
        var properties = new PropertiesCollection();
        foreach (var (existingKey, existingValue) in source.Properties)
        {
            properties[existingKey] = existingValue;
        }

        properties[key] = value;

        return new CatalogDocument
        {
            Id = source.Id,
            Name = source.Name,
            ParentId = source.ParentId,
            Type = source.Type,
            Size = source.Size,
            ChildrenCount = source.ChildrenCount,
            ContentsState = source.ContentsState,
            Status = source.Status,
            Properties = properties
        };
    }

    private static void SaveArtifactRecord(
        IMediaCacheStore store,
        string entryId,
        MediaCacheRecordState state,
        string pluginId,
        string pluginVersion,
        string contentType = "image/png",
        byte[]? bytes = null)
    {
        var payloadBytes = bytes ?? PreviewBytes;
        SaveArtifactRecord(
            store, entryId, state, pluginId, pluginVersion, [new MediaPreviewArtifact(contentType, payloadBytes)]);
    }

    private static void SaveArtifactRecord(
        IMediaCacheStore store,
        string entryId,
        MediaCacheRecordState state,
        string pluginId,
        string pluginVersion,
        IReadOnlyList<MediaPreviewArtifact> artifacts,
        int priority = 0)
    {
        var payloads = new Dictionary<string, byte[]>();
        var references = new List<MediaArtifactReference>();
        for (var index = 0; index < artifacts.Count; index++)
        {
            var key = $"preview:{index}";
            var data = artifacts[index].Data.ToArray();
            payloads[key] = data;
            references.Add(new MediaArtifactReference
            {
                Key = key,
                ContentType = artifacts[index].ContentType,
                Length = data.Length,
                Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)).ToLowerInvariant()
            });
        }

        var fingerprint = $"fingerprint-{entryId}";
        var record = new MediaCacheRecord
        {
            Id = MediaCacheRecord.CreateId(fingerprint, pluginId, pluginVersion, "Preview", "fake.preview", 1),
            EntryId = entryId,
            Fingerprint = fingerprint,
            PluginId = pluginId,
            PluginVersion = pluginVersion,
            Capability = "Preview",
            SchemaId = "fake.preview",
            SchemaVersion = 1,
            Priority = priority,
            State = state,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            LastUsedAtUtc = DateTimeOffset.UtcNow,
            SourceLength = payloads.Values.Sum(data => data.Length),
            Artifacts = references
        }.WithRecalculatedSizes();

        store.Save(new MediaCachePayload(record, payloads));
    }

    private sealed class FakeAudioMetadataCapability : FixtureFileGatherer
    {
        public override TestFileGathererOptions FileOutput => new TestFileGathererOptions("fake.audio", 1)
        {
            Extensions = [".mp3"],
            ContentTypes = ["audio/mpeg"]
        };

        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken) =>
            Task.FromResult(Publish(properties, ("Comments", "captured comment"), (KnownPropertyKeys.Bitrate, 320_000L)));
    }

    private sealed class FakePreviewCapability : FixtureFileGatherer
    {
        public override TestFileGathererOptions FileOutput => new TestFileGathererOptions("fake.preview", 1) { Extensions = [".mp3"] };

        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken) =>
            Task.FromResult(Publish(properties, (KnownPropertyKeys.Thumbnail, new MediaPreviewArtifact("image/png", PreviewBytes))));
    }
}

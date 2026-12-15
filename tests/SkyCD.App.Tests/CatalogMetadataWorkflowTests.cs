using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Host.Media;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Exercises metadata gathering, field requests, and persistence through the catalog workflow.
/// </summary>
public sealed class CatalogMetadataWorkflowTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();

    public void Dispose() => sandbox.Dispose();

    private sealed class Stack : IDisposable
    {
        public Stack()
        {
            Container = new Container();
            new CouchbaseServiceRegistrator().RegisterServices(Container);
            var repositories = Container.Resolve<RepositoryManager>();
            Catalog = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        }

        public Container Container { get; }

        public CatalogDocumentRepository Catalog { get; }

        public void Dispose() => Container.Dispose();
    }

    private static CatalogDocument Entry(string id, string? name = null, string? comment = null)
    {
        var entry = new CatalogDocument
        {
            Id = id,
            Name = name ?? id,
            Type = CatalogDocumentType.File,
            Size = 128
        };
        if (comment is not null)
        {
            entry.Properties["Comment"] = comment;
        }

        return entry;
    }

    [Fact]
    public void MissingDataEditorShowsAndSavesOnlyBlankFileFields()
    {
        using var stack = new Stack();
        using var store = MediaCacheStore.Create();
        var movie = Entry("movie", "movie.mkv");
        movie.Properties["Genre"] = "Drama";
        stack.Catalog.Save(movie.Id, movie);
        var editor = new MissingDataEditor(stack.Catalog, store);

        Assert.Equal(new[] { "Title", "Description" }, editor.GetMissingFields(movie.Id));
        editor.Save(movie.Id, new Dictionary<string, string?>
        {
            ["Title"] = "  Film title  ",
            ["Genre"] = "Comedy",
            ["Description"] = " ",
            [KnownPropertyKeys.FullName] = "unexpected"
        });

        var saved = Assert.IsType<CatalogDocument>(stack.Catalog.Get(movie.Id));
        Assert.Equal("Film title", saved.Properties["Title"]);
        Assert.Equal("Drama", saved.Properties["Genre"]);
        Assert.False(saved.Properties.ContainsKey(KnownPropertyKeys.FullName));
        Assert.Equal(new[] { "Description" }, editor.GetMissingFields(movie.Id));
        Assert.Contains(MediaEntryMetadataProjection.Project(saved, []), field =>
            field.Key == "Title" && Equals(field.Value, "Film title"));
    }

    [Fact]
    public void MissingDataPluginPassKeepsOlderFactsForBlankAndOmittedFields()
    {
        using var stack = new Stack();
        using var store = MediaCacheStore.Create();
        var movie = Entry("movie", "movie.mkv");
        stack.Catalog.Save(movie.Id, movie);
        var workflow = new CatalogMetadataWorkflow(stack.Catalog, store, new MediaExtensionManager([]));
        var fingerprint = MediaSourceFingerprint.ForCatalogEntry(movie, stack.Catalog.GetAll());
        var now = DateTimeOffset.UtcNow;

        workflow.SaveOnlineMetadata(movie.Id, fingerprint,
            new Dictionary<string, string> { ["Title"] = "Earlier title", ["Genre"] = "Drama" },
            [MetadataGatheringResult.Success("imdb", "https://imdb.test/title/1")], now);
        workflow.SaveOnlineMetadata(movie.Id, fingerprint,
            new Dictionary<string, string> { ["title"] = " ", ["Director"] = "New director" },
            [MetadataGatheringResult.Success("wikipedia", "https://wikipedia.test/wiki/Film")],
            now.AddSeconds(1), preserveMissingFacts: true);

        var record = Assert.Single(store.GetRecordsForEntry(movie.Id));
        Assert.Equal("Earlier title", CatalogMetadataWorkflow.ReadValue(record, "Title"));
        Assert.Equal("Drama", CatalogMetadataWorkflow.ReadValue(record, "Genre"));
        Assert.Equal("New director", CatalogMetadataWorkflow.ReadValue(record, "Director"));
        Assert.Equal("imdb, wikipedia", CatalogMetadataWorkflow.ReadValue(record,
            CatalogMetadataWorkflow.OnlineMetadataSourcesKey));
        Assert.Equal("https://imdb.test/title/1 https://wikipedia.test/wiki/Film",
            CatalogMetadataWorkflow.ReadValue(record, CatalogMetadataWorkflow.OnlineMetadataSourceUrlsKey));
        var editor = new MissingDataEditor(stack.Catalog, store);
        Assert.Equal(new[] { "Description" }, editor.GetMissingFields(movie.Id));
    }

    [Fact]
    public void SavedRequiredRulesUseTheMostSpecificTypeAndAllowAnEmptyOverride()
    {
        using var stack = new Stack();
        using var store = MediaCacheStore.Create();
        var optionsRepository = (AppOptionsDocumentRepository)stack.Container.Resolve<RepositoryManager>()
            .For<AppOptionsDocument>();
        var options = optionsRepository.GetOrCreateAppOptions();
        options.RequiredFieldRules =
        [
            new() { FileType = "*/*", Fields = ["Description"] },
            new() { FileType = "video/*", Fields = ["Title"] },
            new() { FileType = "video/mp4", Fields = ["Collection owner"] },
            new() { FileType = "audio/*", Fields = [] },
            new() { FileType = "application/x-home-video", Fields = ["Archive shelf"] }
        ];
        optionsRepository.Save(AppOptionsDocument.DocumentId, options);

        var restored = optionsRepository.GetOrCreateAppOptions();
        var registry = new MimeTypeRegistry();
        registry.SetOverrides([new() { MimeType = "application/x-home-video", Extensions = [".avi"] }]);
        var editor = new MissingDataEditor(stack.Catalog, store, new RequiredFieldRules(restored.RequiredFieldRules, registry));
        var mp4 = Entry("mp4", "clip.mp4");
        var mkv = Entry("mkv", "clip.mkv");
        var audio = Entry("audio", "song.mp3");
        var unknown = Entry("unknown", "item");
        var remapped = Entry("remapped", "clip.avi");
        var storedType = Entry("stored-type", "old.avi");
        storedType.Properties[KnownPropertyKeys.MimeType] = "VIDEO/MP4; profile=example";
        foreach (var item in new[] { mp4, mkv, audio, unknown, remapped, storedType })
        {
            stack.Catalog.Save(item.Id, item);
        }

        Assert.Equal(new[] { "Collection owner" }, editor.GetMissingFields(mp4.Id));
        Assert.Equal(new[] { "Title" }, editor.GetMissingFields(mkv.Id));
        Assert.Empty(editor.GetMissingFields(audio.Id));
        Assert.Equal(new[] { "Description" }, editor.GetMissingFields(unknown.Id));
        Assert.Equal(new[] { "Archive shelf" }, editor.GetMissingFields(remapped.Id));
        Assert.Equal(new[] { "Collection owner" }, editor.GetMissingFields(storedType.Id));

        editor.Save(mp4.Id, new Dictionary<string, string?> { ["Collection owner"] = "Alex" });
        Assert.Equal("Alex", stack.Catalog.Get(mp4.Id)!.Properties["Collection owner"]);
        Assert.Empty(editor.GetMissingFields(mp4.Id));
    }

    private sealed class DescriptionGatherer : IMetadataGatherer
    {
        public string SourceId => "description";
        public string DisplayName => "Description";
        public bool IsOptIn => true;

        public bool IsSupported(MetadataGatheringInput input) => true;

        public int Calls { get; private set; }
        public string? SeenTitle { get; private set; }
        public string? SeenExcerpt { get; private set; }
        public byte[]? SeenThumbnail { get; private set; }
        public byte[]? SeenCover { get; private set; }
        public string? SeenFileName { get; private set; }

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            using var input = new MetadataGatheringInput();
            return GatherAsync(target, properties, input, cancellationToken);
        }

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            Calls++;
            SeenFileName = input.FileName;
            SeenTitle = properties.TryGetValue("Title", out var title) ? title as string : null;
            SeenExcerpt = properties.TryGetValue("TextExcerpt", out var excerpt) ? excerpt as string : null;
            SeenThumbnail = properties.TryGetValue(KnownPropertyKeys.Thumbnail, out var thumbnail) ? thumbnail as byte[] : null;
            SeenCover = properties.TryGetValue(KnownPropertyKeys.CoverImage, out var cover) ? cover as byte[] : null;
            properties[KnownPropertyKeys.Description] = "Generated description";
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }

    private static (MetadataGatheringResult Result, (string Key, string Value)[] Facts) Ok(
        string sourceId, string? sourceUrl, params (string Key, string Value)[] facts) =>
        (MetadataGatheringResult.Success(sourceId, sourceUrl), facts);

    private sealed class MetadataFixture
    {
        public MetadataFixture((MetadataGatheringResult Result, (string Key, string Value)[] Facts)[] completed,
            params string[] sourceIds)
        {
            Manager = new MediaExtensionManager(sourceIds.Select((id, index) =>
                new MediaProvider(id, "1", new Gatherer(this, id, completed)) { PriorityOverride = -index }));
        }

        public MediaExtensionManager Manager { get; }
        public List<string> Requested { get; } = [];
        public int Calls => Requested.Count;
        public MetadataTarget? LastTarget { get; private set; }
        public string? LastLanguage { get; private set; }
        public IReadOnlyDictionary<string, object>? LastProperties { get; private set; }
        public string? LastMimeType { get; private set; }
        public Stream? LastFileStream { get; private set; }
        public IReadOnlyList<string> LastSourceIds => [Requested[^1]];

        private sealed class Gatherer(MetadataFixture fixture, string id,
            (MetadataGatheringResult Result, (string Key, string Value)[] Facts)[] completed) : IMetadataGatherer
        {
            public string SourceId => id;
            public string DisplayName => id;
            public bool IsSupported(MetadataGatheringInput input) => true;

            public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
                CancellationToken cancellationToken) => Task.FromResult(MetadataGatheringResult.Skip(id));

            public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
                MetadataGatheringInput input, CancellationToken cancellationToken)
            {
                fixture.Requested.Add(id);
                fixture.LastTarget = target;
                fixture.LastLanguage = (string)properties["Language"];
                fixture.LastProperties = new Dictionary<string, object>(properties, StringComparer.OrdinalIgnoreCase);
                fixture.LastMimeType = input.MimeType;
                try
                {
                    fixture.LastFileStream = input.Stream;
                }
                catch (MetadataInputStreamUnavailableException)
                {
                    fixture.LastFileStream = null;
                }

                foreach (var source in completed)
                {
                    if (source.Result.SourceId != id) continue;
                    foreach (var (key, value) in source.Facts) properties[key] = value;
                    return Task.FromResult(source.Result);
                }

                return Task.FromResult(MetadataGatheringResult.Skip(id));
            }
        }
    }

    private sealed class SlowSource(TimeSpan delay) : IMetadataGatherer
    {
        public string SourceId => "slow";

        public string DisplayName => "Slow source";

        public IReadOnlyList<string> KnownHosts => [];

        public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken);
            properties["Title"] = "Arrived too late";
            return MetadataGatheringResult.Success(SourceId, "https://slow.test/1");
        }
    }

    private static IMediaCacheStore StoreOf(Stack stack) =>
        new CouchbaseMediaCacheStore(stack.Catalog.Collection.Database);

    private static Dictionary<string, string?> Fields(IMediaCacheStore store, string entryId)
    {
        var record = Assert.Single(store.GetRecordsForEntry(entryId), CatalogMetadataWorkflow.IsOnlineMetadataRecord);
        return record.Metadata.ToDictionary(field => field.Key, field => field.Text, StringComparer.Ordinal);
    }

    [Fact]
    public async Task TargetedMetadataUsesCachedContextAndStoresDescriptionWithoutEditingComments()
    {
        using var stack = new Stack();
        using var store = StoreOf(stack);
        var entry = Entry("entry", "sample.txt", "User comment");
        stack.Catalog.Save(entry.Id, entry);
        var fingerprint = MediaSourceFingerprint.ForCatalogEntry(entry, stack.Catalog.GetAll());
        byte[] image = [137, 80, 78, 71, 13, 10, 26, 10];
        byte[] cover = [137, 80, 78, 71, 0, 0, 0, 1];
        var record = new MediaCacheRecord
        {
            Id = "scanner-result",
            EntryId = entry.Id,
            Fingerprint = fingerprint,
            PluginId = "scanner",
            Capability = "metadata",
            State = MediaCacheRecordState.Captured,
            Metadata = [new() { Key = "TextExcerpt", Type = CachedMetadataType.Text, Text = "Excerpt" }],
            Artifacts =
            [
                new()
                {
                    Key = KnownPropertyKeys.Thumbnail, ContentType = "image/png", Length = image.Length,
                    Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(image))
                },
                new()
                {
                    Key = KnownPropertyKeys.CoverImage, ContentType = "image/png", Length = cover.Length,
                    Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(cover))
                }
            ]
        };
        store.Save(new MediaCachePayload(record, new Dictionary<string, byte[]> { [KnownPropertyKeys.Thumbnail] = image, [KnownPropertyKeys.CoverImage] = cover }));
        var gatherer = new DescriptionGatherer();
        var workflow = new CatalogMetadataWorkflow(stack.Catalog, store,
            new MediaExtensionManager([new MediaProvider("description", "1", gatherer)]));
        workflow.SaveOnlineMetadata(entry.Id, fingerprint, new Dictionary<string, string> { ["Title"] = "Example" },
            [], DateTimeOffset.UtcNow);

        Assert.Null(workflow.ReadField(entry.Id, KnownPropertyKeys.Description));
        Assert.Equal(0, gatherer.Calls);
        await workflow.EnrichAsync(entry.Id, CancellationToken.None, requestedField: KnownPropertyKeys.Description,
            includeOptIn: true);

        Assert.Equal(1, gatherer.Calls);
        Assert.Equal("Example", gatherer.SeenTitle);
        Assert.Equal("Excerpt", gatherer.SeenExcerpt);
        Assert.Equal(image, gatherer.SeenThumbnail);
        Assert.Equal(cover, gatherer.SeenCover);

        var offline = new CatalogMetadataWorkflow(stack.Catalog, store, new MediaExtensionManager([]));
        Assert.Equal("Generated description", offline.ReadField(entry.Id, KnownPropertyKeys.Description));
        Assert.Equal("User comment", stack.Catalog.Get(entry.Id)!.Properties[KnownPropertyKeys.Comment]);
        Assert.False(stack.Catalog.Get(entry.Id)!.Properties.ContainsKey(KnownPropertyKeys.Description));

        offline.ClearField(entry.Id, KnownPropertyKeys.Description);
        Assert.Null(offline.ReadField(entry.Id, KnownPropertyKeys.Description));
        Assert.Equal("Example", offline.ReadField(entry.Id, "Title"));
        Assert.Equal(1, gatherer.Calls);
    }

    [Fact]
    public async Task PropertiesOffersGenerationForAnEmptyDescription()
    {
        using var stack = new Stack();
        using var store = StoreOf(stack);
        var entry = Entry("entry");
        stack.Catalog.Save(entry.Id, entry);
        var gatherer = new DescriptionGatherer();
        var workflow = new CatalogMetadataWorkflow(stack.Catalog, store,
            new MediaExtensionManager([new MediaProvider("description", "1", gatherer)]));
        var dialog = new PropertiesDialogViewModel(entry.Id, entry.Name, string.Empty, string.Empty, entry.Properties);

        dialog.InitializeDescription(workflow, entry.Id);

        Assert.Contains(dialog.DescriptionHeader, dialog.InfoProperties.Keys);
        Assert.True(dialog.Description!.CanGenerate);
        await dialog.Description.GenerateCommand.ExecuteAsync(null);
        Assert.Equal("Generated description", dialog.InfoProperties[dialog.DescriptionHeader]);
        Assert.Equal(1, gatherer.Calls);
    }

    [Fact]
    public async Task ExplicitAudioDescriptionReceivesTheAvailableSourceStream()
    {
        using var stack = new Stack();
        using var store = StoreOf(stack);
        using var workspace = new TestWorkspace();
        var entry = Entry("audio", "sample.mp3");
        var path = Path.Combine(workspace.Root, entry.Name);
        await File.WriteAllBytesAsync(path, new byte[entry.Size]);
        entry.Properties[KnownPropertyKeys.FullName] = path;
        stack.Catalog.Save(entry.Id, entry);
        var gatherer = new DescriptionGatherer();
        var workflow = new CatalogMetadataWorkflow(stack.Catalog, store,
            new MediaExtensionManager([new MediaProvider("description", "1", gatherer)]));

        Assert.True(await workflow.EnrichAsync(entry.Id, CancellationToken.None,
            requestedField: KnownPropertyKeys.Description, includeOptIn: true));
        Assert.Equal(entry.Name, gatherer.SeenFileName);
    }

    [Fact]
    public async Task FillMissingMetadataSkipsPreviouslyPopulatedOptInFields()
    {
        using var stack = new Stack();
        using var store = StoreOf(stack);
        var entry = Entry("entry");
        stack.Catalog.Save(entry.Id, entry);
        var gatherer = new DescriptionGatherer();
        var workflow = new CatalogMetadataWorkflow(stack.Catalog, store,
            new MediaExtensionManager([new MediaProvider("description", "1", gatherer)]));

        await workflow.EnrichAsync(entry.Id, CancellationToken.None, preserveMissingFacts: true, includeOptIn: true,
            missingFields: [KnownPropertyKeys.Description]);
        await workflow.EnrichAsync(entry.Id, CancellationToken.None, preserveMissingFacts: true, includeOptIn: true,
            missingFields: [KnownPropertyKeys.Description]);

        Assert.Equal(1, gatherer.Calls);
        Assert.Equal("Generated description", workflow.ReadField(entry.Id, KnownPropertyKeys.Description));
    }

    [Fact]
    public async Task MetadataLookup_PassesExistingVideoTitleGenreAndTypeToWikipedia()
    {
        using var stack = new Stack();
        using var store = StoreOf(stack);
        var entry = Entry("entry", name: "video.mkv");
        entry.Properties["Title"] = "Example";
        entry.Properties["Genre"] = "Drama|Horror";
        entry.Properties["Type"] = "Movie";
        stack.Catalog.Save("entry", entry);
        var online = new MetadataFixture([], "wikipedia");
        var service = new CatalogMetadataWorkflow(stack.Catalog, store, online.Manager);

        await service.EnrichAsync("entry", CancellationToken.None);

        Assert.Equal("Example", online.LastTarget?.Value);
        Assert.Equal("Drama|Horror", online.LastProperties!["Genre"]);
        Assert.Equal("Movie", online.LastProperties!["Type"]);
        Assert.Equal("video/x-matroska", online.LastMimeType);
    }

    [Fact]
    public async Task OnlyCompletedGatherersContributeProvenance()
    {
        using var stack = new Stack();
        using var store = StoreOf(stack);
        var entry = Entry("entry", name: "entry.mkv");
        entry.Properties["ScannedImdbId"] = "665202";
        stack.Catalog.Save("entry", entry);
        var online = new MetadataFixture(
        [
            Ok("wikipedia", "https://en.wikipedia.test/wiki/Film", ("Title", "From Wiki"))
        ], "imdb", "wikipedia");
        var service = new CatalogMetadataWorkflow(stack.Catalog, store, online.Manager);

        await service.EnrichAsync("entry", CancellationToken.None);

        var fields = Fields(store, "entry");
        Assert.Equal("From Wiki", fields["Title"]);
        Assert.Equal("wikipedia", fields[CatalogMetadataWorkflow.OnlineMetadataSourcesKey]);
        Assert.DoesNotContain("imdb.test", fields[CatalogMetadataWorkflow.OnlineMetadataSourceUrlsKey]);
    }

    [Fact]
    public async Task SlowOnlineSource_TimesOut()
    {
        using var stack = new Stack();
        using var store = StoreOf(stack);
        stack.Catalog.Save("entry", Entry("entry"));
        var manager = new MediaExtensionManager(
        [
            new MediaProvider("slow-plugin", "1.0.0", new SlowSource(TimeSpan.FromSeconds(10)))
        ]);
        var service = new CatalogMetadataWorkflow(stack.Catalog, store, manager,
            onlineMetadataTimeout: TimeSpan.FromMilliseconds(50));

        var stopwatch = Stopwatch.StartNew();
        await service.EnrichAsync("entry", CancellationToken.None);
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"lookup took {stopwatch.Elapsed}");
        var record = Assert.Single(store.GetRecordsForEntry("entry"), CatalogMetadataWorkflow.IsOnlineMetadataRecord);
        Assert.DoesNotContain(record.Metadata, field => field.Key == "Title");
    }

    [Theory]
    [InlineData("application/pdf", true, false)]
    [InlineData("application/pdf", true, true)]
    [InlineData(null, true, true)]
    [InlineData("video/mp4", false, true)]
    public async Task VideoEnrichment_PassesCurrentFileContextToProvidersWithStoredIds(
        string? contentType, bool isFile, bool fillMissingData)
    {
        using var stack = new Stack();
        using var store = StoreOf(stack);
        var entry = Entry("entry", "The Film.unknown-extension");
        entry.Properties[KnownPropertyKeys.MimeType] = "video/mp4";
        entry.Properties["ImdbId"] = "123";
        entry.Properties["AniDbId"] = "456";
        entry.Properties["ScannedAnimeNewsNetworkId"] = "789";
        stack.Catalog.Save(entry.Id, entry);

        var online = new MetadataFixture([], "imdb", "anidb", "ann", "wikipedia");
        var service = new CatalogMetadataWorkflow(stack.Catalog, store, online.Manager);

        await service.EnrichAsync(entry.Id, CancellationToken.None, preserveMissingFacts: fillMissingData);

        Assert.Equal(["imdb", "anidb", "ann", "wikipedia"], online.Requested);
        Assert.Equal("The Film", online.LastTarget!.Value);
        Assert.Equal("123", online.LastProperties!["ImdbId"]);
        Assert.Equal("video/mp4", online.LastMimeType);
        Assert.Equal(0, await online.LastFileStream!.ReadAsync(new byte[1]));

        entry = stack.Catalog.Get(entry.Id)!;
        entry.Properties.Remove(KnownPropertyKeys.MimeType);
        entry.Properties.Remove(KnownPropertyKeys.MimeType);
        if (contentType is not null)
        {
            entry.Properties[KnownPropertyKeys.MimeType] = contentType;
        }
        if (!isFile)
        {
            entry = new CatalogDocument
            {
                Id = entry.Id,
                Name = entry.Name,
                Size = entry.Size,
                Type = CatalogDocumentType.Folder,
                Properties = entry.Properties
            };
        }
        stack.Catalog.Save(entry.Id, entry);
        online.Requested.Clear();

        await service.EnrichAsync(entry.Id, CancellationToken.None, preserveMissingFacts: fillMissingData);

        Assert.Equal(["imdb", "anidb", "ann", "wikipedia"], online.Requested);
        Assert.Equal("The Film", online.LastTarget!.Value);
        Assert.Equal("123", online.LastProperties!["ImdbId"]);
        if (isFile)
        {
            Assert.NotNull(online.LastFileStream);
            Assert.Equal(contentType, online.LastMimeType);
        }
        else
        {
            Assert.Null(online.LastFileStream);
        }
    }

    [Fact]
    public async Task OptInFileGatherer_IsCachedAndSuppliesFactsToOnlineGatherers()
    {
        using var stack = new Stack();
        using var store = StoreOf(stack);
        using var workspace = new TestWorkspace();
        var path = Path.Combine(workspace.Root, "The.Office.S02E03.mkv");
        await File.WriteAllBytesAsync(path, [1]);
        var entry = new CatalogDocument
        {
            Id = "entry",
            Name = Path.GetFileName(path),
            Type = CatalogDocumentType.File,
            Size = 1
        };
        entry.Properties[KnownPropertyKeys.FullName] = path;
        stack.Catalog.Save("entry", entry);
        var order = new List<string>();
        var identity = new RecordingVideoIdentitySource(order);
        var imdb = new RecordingImdbSource(order);
        var online = new MediaExtensionManager(
        [
            new MediaProvider("fixture.identity", "1", identity) { PriorityOverride = 10 },
            new MediaProvider("fixture.imdb", "1", imdb)
        ]);
        var service = new CatalogMetadataWorkflow(stack.Catalog, store, online);

        await service.EnrichAsync("entry", CancellationToken.None);

        Assert.Equal([identity.SourceId, "imdb"], order);
        Assert.Equal("665202", imdb.ObservedProperties!["ImdbId"]);
        Assert.Equal("video/x-matroska", imdb.ObservedProperties[KnownPropertyKeys.MimeType]);
        Assert.Equal(1L, imdb.ObservedProperties["Length"]);
        Assert.Equal(MetadataTargetKind.Text, imdb.Target?.Kind);
        Assert.Equal("Office Olympics", Fields(store, "entry")["Title"]);
        Assert.Contains(store.GetRecordsForEntry(entry.Id), record =>
            record.PluginId == "fixture.identity" && record.State == MediaCacheRecordState.Captured);

        order.Clear();
        await service.EnrichAsync("entry", CancellationToken.None);

        Assert.Equal(["imdb"], order);
        Assert.Equal("665202", imdb.ObservedProperties!["ImdbId"]);
    }

    private sealed class RecordingVideoIdentitySource(List<string> order) : IMetadataGatherer
    {
        public string SourceId => "test-file-identity";
        public bool IsOptIn => true;
        public string DisplayName => "Fixture video identity";
        public bool IsSupported(MetadataGatheringInput input) => input.FileName is not null &&
            input.MimeType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true;
        public IReadOnlyList<string> KnownHosts => [];

        public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            using var input = new MetadataGatheringInput();
            return await GatherAsync(target, properties, input, cancellationToken);
        }

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            order.Add(SourceId);
            Assert.True(input.Stream.CanRead);
            properties["ImdbId"] = "665202";
            properties["Title"] = "The Office";
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }

    private sealed class RecordingImdbSource(List<string> order) : IMetadataGatherer
    {
        public string SourceId => "imdb";
        public string DisplayName => "IMDb";
        public IReadOnlyList<string> KnownHosts => ["imdb.com"];
        public MetadataTarget? Target { get; private set; }
        public Dictionary<string, object>? ObservedProperties { get; private set; }

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            order.Add(SourceId);
            Target = target;
            ObservedProperties = new Dictionary<string, object>(properties);
            properties["Title"] = "Office Olympics";
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }

    [Theory]
    [InlineData("unknown.epub", "skycd.ebook.metadata", "openlibrary", "9780140328721")]
    [InlineData("unknown.cbz", "skycd.ecomic.metadata", "openlibrary", "A Writer")]
    [InlineData("unknown.flac", "skycd.audio.metadata", "musicbrainz", "An Artist")]
    public async Task TaggedMedia_EnrichesAfterTheSourceFileIsGone(string filename, string schema, string source,
        string queryEvidence)
    {
        using var stack = new Stack();
        using var store = StoreOf(stack);
        var entry = Entry("entry", filename);
        stack.Catalog.Save(entry.Id, entry);
        var fingerprint = MediaSourceFingerprint.ForCatalogEntry(entry);
        var now = DateTimeOffset.UtcNow;
        void Capture(string provider, Dictionary<string, string> tags)
        {
            var record = new MediaCacheRecord
            {
                Id = MediaCacheRecord.CreateId(fingerprint, provider, "1", "metadata", schema, 1),
                EntryId = entry.Id,
                Fingerprint = fingerprint,
                PluginId = provider,
                PluginVersion = "1",
                Capability = "metadata",
                SchemaId = schema,
                SchemaVersion = 1,
                State = MediaCacheRecordState.Captured,
                CapturedAtUtc = now,
                LastUsedAtUtc = now,
                Metadata = tags.Select(tag => new MediaMetadataValueRecord
                {
                    Key = tag.Key,
                    Text = tag.Value,
                    Type = CachedMetadataType.Text
                }).ToList(),
                SchemaFields = tags.Keys.Select(key =>
                    new MediaMetadataFieldRecord { Key = key, Type = CachedMetadataType.Text }).ToList()
            };
            store.Save(new MediaCachePayload(record.WithRecalculatedSizes()));
        }

        if (schema == "skycd.ecomic.metadata")
        {
            Capture("test.ecomic", new Dictionary<string, string> { ["Series"] = "A Comic", ["Writer"] = "A Writer" });
        }
        else if (source == "openlibrary")
        {
            Capture("test.ebook", new Dictionary<string, string> { ["Identifier"] = "urn:isbn:978-0-14-032872-1" });
            Capture("test.other-ebook", new Dictionary<string, string> { ["Identifier"] = "0140328726" });
        }
        else
        {
            Capture("test.audio", new Dictionary<string, string> { ["Title"] = "A Track", ["Artist"] = "An Artist" });
        }

        var online = new MetadataFixture(
            [Ok(source, null, ("Title", "Matched title"))], "imdb", "musicbrainz", "openlibrary");
        var service = new CatalogMetadataWorkflow(stack.Catalog, store, online.Manager);

        await service.EnrichAsync(entry.Id, CancellationToken.None);

        Assert.Equal([source], online.LastSourceIds);
        Assert.Contains(queryEvidence, online.LastTarget!.Value);
        Assert.NotEmpty(online.LastProperties!);
        Assert.Null(online.LastFileStream);
        Assert.Equal("Matched title", Fields(store, entry.Id)["Title"]);
    }

    [Fact]
    public async Task TaggedMedia_WithoutScannerMetadata_DoesNotAskTheLookupSource()
    {
        using var stack = new Stack();
        using var store = StoreOf(stack);
        var entry = Entry("entry", "unknown.flac");
        stack.Catalog.Save(entry.Id, entry);
        var online = new MetadataFixture([], "musicbrainz");
        var service = new CatalogMetadataWorkflow(stack.Catalog, store, online.Manager);

        await service.EnrichAsync(entry.Id, CancellationToken.None);

        Assert.Equal(0, online.Calls);
    }

    [Fact]
    public async Task CatalogRequest_PassesStoredIdentifierAndResolvedContentType()
    {
        using var stack = new Stack();
        using var store = StoreOf(stack);
        var entry = Entry("entry", "Series.S01E01");
        entry.Properties[KnownPropertyKeys.MimeType] = "video/x-msvideo";
        entry.Properties["AniDbId"] = "123";
        stack.Catalog.Save("entry", entry);
        var online = new MetadataFixture([], "anidb", "ann", "imdb", "wikipedia");
        var service = new CatalogMetadataWorkflow(stack.Catalog, store, online.Manager);

        await service.EnrichAsync("entry", CancellationToken.None);

        Assert.Equal("123", online.LastProperties!["AniDbId"]);
        Assert.Equal("Series.S01E01", online.LastProperties!["FileName"]);
        Assert.Equal("video/x-msvideo", online.LastMimeType);
        Assert.Equal(MetadataTargetKind.Text, online.LastTarget!.Kind);
    }

    [Theory]
    [InlineData("anidb", "AniDbId", true)]
    [InlineData("ann", "AnimeNewsNetworkId", true)]
    [InlineData("anidb", "ScannedAniDbId", false)]
    [InlineData("ann", "ScannedAnimeNewsNetworkId", false)]
    public async Task CatalogRequest_PassesCachedPluginAndLegacyAnimeIdentifiers(
        string source, string propertyKey, bool fromPlugin)
    {
        using var stack = new Stack();
        using var store = StoreOf(stack);
        const string videoName = "Example Anime.mkv";
        var entry = Entry("entry", videoName);
        if (!fromPlugin)
        {
            entry.Properties[propertyKey] = "123";
        }

        stack.Catalog.Save(entry.Id, entry);
        if (fromPlugin)
        {
            var fingerprint = MediaSourceFingerprint.ForCatalogEntry(entry);
            var now = DateTimeOffset.UtcNow;
            var record = new MediaCacheRecord
            {
                Id = MediaCacheRecord.CreateId(fingerprint, "fixture.nfo", "1", "metadata", "nfo-sidecar", 1),
                EntryId = entry.Id,
                Fingerprint = fingerprint,
                PluginId = "fixture.nfo",
                PluginVersion = "1",
                Capability = "metadata",
                SchemaId = "nfo-sidecar",
                SchemaVersion = 1,
                State = MediaCacheRecordState.Captured,
                CapturedAtUtc = now,
                LastUsedAtUtc = now,
                Metadata = [new MediaMetadataValueRecord { Key = propertyKey, Text = "123", Type = CachedMetadataType.Text }],
                SchemaFields = [new MediaMetadataFieldRecord { Key = propertyKey, Type = CachedMetadataType.Text }]
            };
            store.Save(new MediaCachePayload(record.WithRecalculatedSizes()));
        }

        var online = new MetadataFixture([], source);
        var service = new CatalogMetadataWorkflow(stack.Catalog, store, online.Manager);

        await service.EnrichAsync(entry.Id, CancellationToken.None);

        Assert.Equal(1, online.Calls);
        Assert.Equal(source, Assert.Single(online.LastSourceIds!));
        Assert.Equal("123", online.LastProperties![propertyKey]);
        Assert.Equal(videoName, online.LastProperties!["FileName"]);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        var current = Volatile.Read(ref target);
        while (value > current)
        {
            var previous = Interlocked.CompareExchange(ref target, value, current);
            if (previous == current)
            {
                return;
            }

            current = previous;
        }
    }
}

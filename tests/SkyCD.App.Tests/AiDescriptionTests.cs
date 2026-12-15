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
/// Issue #462: AI descriptions must be readable and searchable offline, must never generate as a side
/// effect of reading, must stay separate from user comments, and explicit passes must be cancellable.
/// </summary>
public sealed class AiDescriptionTests : IDisposable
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
        Assert.Equal("Earlier title", CatalogDescriptionService.ReadValue(record, "Title"));
        Assert.Equal("Drama", CatalogDescriptionService.ReadValue(record, "Genre"));
        Assert.Equal("New director", CatalogDescriptionService.ReadValue(record, "Director"));
        Assert.Equal("imdb, wikipedia", CatalogDescriptionService.ReadValue(record,
            CatalogDescriptionService.OnlineMetadataSourcesKey));
        Assert.Equal("https://imdb.test/title/1 https://wikipedia.test/wiki/Film",
            CatalogDescriptionService.ReadValue(record, CatalogDescriptionService.OnlineMetadataSourceUrlsKey));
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

    private static void SaveDescription(Stack stack, IMediaCacheStore store, string entryId, string text,
        string destination = "local-inference")
    {
        var descriptions = new CatalogDescriptionService(stack.Catalog, store);
        var context = descriptions.Build(entryId, new(Filename: true, Metadata: true, Text: true));
        descriptions.Save(context, new GeneratedDescription(
            text, "fake-agent", "fake-model", "1.0.0", "prompt-v1", "English",
            "content-based AI description", destination, DateTimeOffset.UtcNow));
    }

    private sealed class FakeCapability : IDescriptionGeneratorCapability, IDescriptionGenerationPlanner
    {
        private readonly Func<DescriptionContext, CancellationToken, Task<GeneratedDescription>>? generate;
        private readonly DescriptionGenerationPlan plan;
        private int calls;

        public FakeCapability(
            Func<DescriptionContext, CancellationToken, Task<GeneratedDescription>>? generate = null,
            DescriptionGenerationPlan? plan = null)
        {
            this.generate = generate;
            this.plan = plan ?? new DescriptionGenerationPlan(
                true, "fake-provider", "2.0.0", "fake-model", "cloud",
                new DescriptionContextOptions(Filename: true, Metadata: true));
        }

        public int Calls => Volatile.Read(ref calls);

        public string ImplementationId => "fake";

        public string ImplementationName => "Fake";


        public Task<GeneratedDescription> GenerateAsync(DescriptionContext context, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref calls);
            return generate is null
                ? Task.FromResult(Describe($"generated-{call}"))
                : generate(context, cancellationToken);
        }

        public DescriptionGenerationPlan GetPlan() => plan;

        public static GeneratedDescription Describe(string text) => new(
            text, "fake-agent", "fake-model", "1.0.0", "prompt-v1", "English",
            "content-based AI description", "cloud", DateTimeOffset.UtcNow);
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
        var record = Assert.Single(store.GetRecordsForEntry(entryId), CatalogDescriptionService.IsOnlineMetadataRecord);
        return record.Metadata.ToDictionary(field => field.Key, field => field.Text, StringComparer.Ordinal);
    }

    [Fact]
    public void StoredDescription_ReadsOffline_WithProvenanceSeparateFromComments()
    {
        using var stack = new Stack();
        using var store = new CouchbaseMediaCacheStore(stack.Catalog.Collection.Database);
        var entry = Entry("offline", comment: "User comment");
        stack.Catalog.Save(entry.Id, entry);
        SaveDescription(stack, store, entry.Id, "Stored generated description");

        var service = new AiDescriptionService(stack.Catalog, store, capability: null);
        var details = service.Read(entry.Id);

        Assert.Equal(AiDescriptionState.Current, details.State);
        Assert.Equal("Stored generated description", details.Text);
        Assert.Equal("fake-agent", details.Agent);
        Assert.Equal("fake-model", details.Model);
        Assert.Equal("1.0.0", details.PluginVersion);
        Assert.Equal("prompt-v1", details.PromptVersion);
        Assert.Equal("English", details.Language);
        Assert.Equal("local-inference", details.ProcessingDestination);
        Assert.NotNull(details.GeneratedAtUtc);
        Assert.False(service.GetProviderInfo().IsPluginAvailable);

        var projection = MediaEntryMetadataProjection.Project(
            stack.Catalog.Get(entry.Id), store.GetRecordsForEntry(entry.Id));
        var description = Assert.Single(projection, field => field.Key == CatalogDescriptionService.DescriptionFieldKey);
        Assert.Equal("Stored generated description", description.Value);
        Assert.Equal(MediaMetadataOrigin.Captured, description.Origin);
        var comment = Assert.Single(projection, field => field.Key == "Comment");
        Assert.Equal("User comment", comment.Value);
        Assert.Equal(MediaMetadataOrigin.UserEdited, comment.Origin);

        var searchFields = new MediaCacheSearchFieldProvider(store).OpenLookup()(entry).ToArray();
        Assert.Contains(searchFields, field => field.Value == "Stored generated description" && field.Key != "Comment");
        Assert.Contains(searchFields, field => field.Key == "Comment" && field.Value == "User comment");
        Assert.Equal("User comment", stack.Catalog.Get(entry.Id)!.Properties["Comment"]);
    }

    [Fact]
    public void ReadingAndSearching_NeverInvokesTheProvider()
    {
        using var stack = new Stack();
        using var store = new CouchbaseMediaCacheStore(stack.Catalog.Collection.Database);
        stack.Catalog.Save("read-only", Entry("read-only"));
        SaveDescription(stack, store, "read-only", "Already captured");

        var capability = new FakeCapability((_, _) => throw new InvalidOperationException("provider must not run"));
        var service = new AiDescriptionService(stack.Catalog, store, capability);
        var details = service.Read("read-only");
        _ = service.GetProviderInfo();
        _ = MediaEntryMetadataProjection.Project(stack.Catalog.Get("read-only"), store.GetRecordsForEntry("read-only"));
        _ = new MediaCacheSearchFieldProvider(store).OpenLookup()(stack.Catalog.Get("read-only")!).ToArray();

        Assert.Equal("Already captured", details.Text);
        Assert.Equal(0, capability.Calls);
    }

    [Fact]
    public async Task ExplicitGeneration_SkipsUnchanged_AndRegeneratesOnlyWhenAsked()
    {
        using var stack = new Stack();
        using var store = new CouchbaseMediaCacheStore(stack.Catalog.Collection.Database);
        stack.Catalog.Save("entry", Entry("entry"));
        var capability = new FakeCapability();
        var service = new AiDescriptionService(stack.Catalog, store, capability);

        var first = await service.GenerateAsync("entry", regenerate: false, CancellationToken.None);
        Assert.False(first.Skipped);
        Assert.Equal("generated-1", first.Details.Text);
        Assert.Equal(1, capability.Calls);

        var second = await service.GenerateAsync("entry", regenerate: false, CancellationToken.None);
        Assert.True(second.Skipped);
        Assert.Equal("generated-1", second.Details.Text);
        Assert.Equal(1, capability.Calls);

        var third = await service.GenerateAsync("entry", regenerate: true, CancellationToken.None);
        Assert.False(third.Skipped);
        Assert.Equal("generated-2", third.Details.Text);
        Assert.Equal(2, capability.Calls);
        Assert.Equal(AiDescriptionState.Current, third.Details.State);
    }

    [Fact]
    public void ChangedEntry_MarksDescriptionStale_ButKeepsItReadable()
    {
        using var stack = new Stack();
        using var store = new CouchbaseMediaCacheStore(stack.Catalog.Collection.Database);
        stack.Catalog.Save("entry", Entry("entry", name: "Original"));
        SaveDescription(stack, store, "entry", "Description of the original");

        var changed = Entry("entry", name: "Renamed");
        stack.Catalog.Save("entry", changed);

        var details = new AiDescriptionService(stack.Catalog, store).Read("entry");
        Assert.Equal(AiDescriptionState.Stale, details.State);
        Assert.True(details.HasText);
        Assert.Equal("Description of the original", details.Text);
    }

    [Fact]
    public async Task FailedGeneration_SurfacesErrorAndKeepsEarlierDescription()
    {
        using var stack = new Stack();
        using var store = new CouchbaseMediaCacheStore(stack.Catalog.Collection.Database);
        stack.Catalog.Save("entry", Entry("entry", comment: "User comment"));
        SaveDescription(stack, store, "entry", "Earlier accepted");
        var capability = new FakeCapability((_, _) =>
            Task.FromException<GeneratedDescription>(new InvalidOperationException("agent crashed")));
        var service = new AiDescriptionService(stack.Catalog, store, capability);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.GenerateAsync("entry", regenerate: true, CancellationToken.None));
        Assert.Equal("Earlier accepted", service.Read("entry").Text);
        Assert.Equal("User comment", stack.Catalog.Get("entry")!.Properties["Comment"]);

        var viewModel = new DescriptionViewModel(catalogDescription: null, service: service, entryId: "entry");
        await viewModel.GenerateCommand.ExecuteAsync(null);
        Assert.True(viewModel.HasError);
        Assert.Contains("agent crashed", viewModel.ErrorText, StringComparison.Ordinal);
        Assert.Equal("Earlier accepted", viewModel.DescriptionText);
        Assert.Equal("User comment", stack.Catalog.Get("entry")!.Properties["Comment"]);
    }

    [Fact]
    public async Task SingleAndBatchFailuresUseTheOwningDescriptionPluginCatalog()
    {
        const string pluginId = "sample.description-failure";
        const string catalog = "plugins.sample.description-failure";
        const string message = "The description provider could not open its input.";
        const string diagnostic = "private provider diagnostic";
        var localizer = LocalizationService.Current;
        localizer.Register(catalog, culture => culture == "en" ? """
            exceptions:
              system:
                io:
                  io_exception: "The description provider could not open its input."
            """ : null);
        try
        {
            using var stack = new Stack();
            using var store = new CouchbaseMediaCacheStore(stack.Catalog.Collection.Database);
            stack.Catalog.Save("entry", Entry("entry"));
            var exception = new IOException(diagnostic);
            var capability = new FakeCapability((_, _) => Task.FromException<GeneratedDescription>(exception));
            var manager = new DescriptionExtensionManager([capability], _ => pluginId);
            var service = new AiDescriptionService(stack.Catalog, store, manager.Capability, pluginId: manager.ActivePluginId);

            var failure = await Assert.ThrowsAsync<IOException>(() =>
                service.GenerateAsync("entry", regenerate: true, CancellationToken.None));
            Assert.Same(exception, failure);
            var viewModel = new DescriptionViewModel(catalogDescription: null, service: service, entryId: "entry");
            await viewModel.GenerateCommand.ExecuteAsync(null);
            Assert.Contains(message, viewModel.ErrorText, StringComparison.Ordinal);
            Assert.DoesNotContain(diagnostic, viewModel.ErrorText, StringComparison.Ordinal);

            var batch = await service.GenerateBatchAsync(["entry"], regenerate: true, progress: null, CancellationToken.None);
            Assert.Equal(message, Assert.Single(batch.Items).Error);
        }
        finally
        {
            localizer.Unregister(catalog);
        }
    }

    [Fact]
    public async Task CatalogDescription_WinsOverStoredAiText_AndIsNotRegenerated()
    {
        using var stack = new Stack();
        using var store = new CouchbaseMediaCacheStore(stack.Catalog.Collection.Database);
        var entry = Entry("entry", comment: "Existing comment");
        entry.Properties["Description"] = "Imported description";
        stack.Catalog.Save("entry", entry);
        SaveDescription(stack, store, "entry", "Generated text");
        var capability = new FakeCapability((_, _) =>
            Task.FromException<GeneratedDescription>(new InvalidOperationException("generation must not run")));
        var service = new AiDescriptionService(stack.Catalog, store, capability);

        var viewModel = new DescriptionViewModel("Imported description", service, "entry");

        Assert.True(viewModel.HasDescription);
        Assert.False(viewModel.IsAiSourced);
        Assert.Equal("Imported description", viewModel.DescriptionText);
        Assert.False(viewModel.CanGenerate);
        Assert.False(viewModel.CanClear);

        await viewModel.GenerateCommand.ExecuteAsync(null);

        Assert.Equal(0, capability.Calls);
        Assert.Equal("Imported description", stack.Catalog.Get("entry")!.Properties["Description"]);
        Assert.Equal("Generated text", service.Read("entry").Text);
        Assert.Equal("Existing comment", stack.Catalog.Get("entry")!.Properties["Comment"]);
    }

    [Fact]
    public void AiDescription_FillsEmptyDescription_AndCopyOrClearLeaveCommentsAlone()
    {
        using var stack = new Stack();
        using var store = new CouchbaseMediaCacheStore(stack.Catalog.Collection.Database);
        stack.Catalog.Save("entry", Entry("entry", comment: "Existing comment"));
        SaveDescription(stack, store, "entry", "Generated text");
        var service = new AiDescriptionService(stack.Catalog, store);

        var viewModel = new DescriptionViewModel(catalogDescription: null, service: service, entryId: "entry");
        string? copied = null;
        viewModel.CopyRequested += text => copied = text;

        Assert.True(viewModel.IsAiSourced);
        Assert.Equal("Generated text", viewModel.DescriptionText);
        Assert.Contains("fake-agent", viewModel.SourceText, StringComparison.Ordinal);

        viewModel.CopyCommand.Execute(null);
        Assert.Equal("Generated text", copied);
        Assert.Equal("Existing comment", stack.Catalog.Get("entry")!.Properties["Comment"]);

        viewModel.ClearCommand.Execute(null);
        Assert.False(viewModel.HasDescription);
        Assert.Null(service.Read("entry").Text);
        Assert.Equal("Existing comment", stack.Catalog.Get("entry")!.Properties["Comment"]);
    }

    [Fact]
    public async Task Batch_ReportsPerItemOutcomes_WithBoundedConcurrency()
    {
        using var stack = new Stack();
        using var store = new CouchbaseMediaCacheStore(stack.Catalog.Collection.Database);
        foreach (var id in new[] { "a", "b", "c", "d" })
        {
            stack.Catalog.Save(id, Entry(id));
        }

        var running = 0;
        var observed = 0;
        var capability = new FakeCapability(async (context, cancellationToken) =>
        {
            var current = Interlocked.Increment(ref running);
            InterlockedMax(ref observed, current);
            await Task.Delay(80, cancellationToken);
            Interlocked.Decrement(ref running);
            if (context.EntryId == "b")
            {
                throw new InvalidOperationException("per-item failure");
            }

            return FakeCapability.Describe("generated for " + context.EntryId);
        });
        var service = new AiDescriptionService(stack.Catalog, store, capability);

        var result = await service.GenerateBatchAsync(["a", "b", "c", "d"], regenerate: false, progress: null, CancellationToken.None);

        Assert.Equal(4, result.Items.Count);
        Assert.Equal(3, result.GeneratedCount);
        Assert.Equal(1, result.FailedCount);
        var failure = Assert.Single(result.Items, item => item.Outcome == AiDescriptionBatchItemOutcome.Failed);
        Assert.Equal("b", failure.EntryId);
        Assert.Contains("per-item failure", failure.Error, StringComparison.Ordinal);
        Assert.True(observed <= AiDescriptionService.MaxBatchConcurrency, $"observed {observed} concurrent calls");
        Assert.Equal("generated for a", service.Read("a").Text);
        Assert.Equal(AiDescriptionState.Unavailable, service.Read("b").State);
    }

    [Fact]
    public async Task Batch_SkipsUnchangedEntries_UnlessRegenerationIsRequested()
    {
        using var stack = new Stack();
        using var store = new CouchbaseMediaCacheStore(stack.Catalog.Collection.Database);
        stack.Catalog.Save("a", Entry("a"));
        stack.Catalog.Save("b", Entry("b"));
        SaveDescription(stack, store, "a", "Existing description");
        var capability = new FakeCapability();
        var service = new AiDescriptionService(stack.Catalog, store, capability);

        var result = await service.GenerateBatchAsync(["a", "b"], regenerate: false, progress: null, CancellationToken.None);

        Assert.Equal(1, result.SkippedCount);
        Assert.Equal(1, result.GeneratedCount);
        Assert.Equal("Existing description", service.Read("a").Text);
        Assert.Equal(1, capability.Calls);
    }

    [Fact]
    public async Task CancelledBatch_MarksUnfinishedItemsCancelled_AndLeavesEarlierDescriptions()
    {
        using var stack = new Stack();
        using var store = new CouchbaseMediaCacheStore(stack.Catalog.Collection.Database);
        foreach (var id in new[] { "a", "b", "c", "d" })
        {
            stack.Catalog.Save(id, Entry(id));
        }

        stack.Catalog.Save("a", Entry("a", comment: "User comment"));
        SaveDescription(stack, store, "a", "Earlier accepted");
        var capability = new FakeCapability(async (context, cancellationToken) =>
        {
            await Task.Delay(400, cancellationToken);
            return FakeCapability.Describe("generated for " + context.EntryId);
        });
        var service = new AiDescriptionService(stack.Catalog, store, capability);
        using var cancellation = new CancellationTokenSource();

        var run = service.GenerateBatchAsync(["a", "b", "c", "d"], regenerate: false, progress: null,
            cancellation.Token);
        await Task.Delay(60);
        cancellation.Cancel();
        var result = await run;

        Assert.Contains(result.Items, item => item.Outcome == AiDescriptionBatchItemOutcome.Cancelled);
        Assert.DoesNotContain(result.Items, item => item.Outcome == AiDescriptionBatchItemOutcome.Failed);
        Assert.Equal("Earlier accepted", service.Read("a").Text);
        Assert.Equal("User comment", stack.Catalog.Get("a")!.Properties["Comment"]);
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
    public async Task DescriptionGeneration_UsesPersistedFactsWithoutMetadataLookup()
    {
        using var stack = new Stack();
        using var store = StoreOf(stack);
        var entry = Entry("entry", name: "entry.mkv");
        entry.Properties["ScannedImdbId"] = "665202";
        stack.Catalog.Save("entry", entry);
        DescriptionContext? observed = null;
        var capability = new FakeCapability((context, _) =>
        {
            observed = context;
            return Task.FromResult(FakeCapability.Describe("generated"));
        });
        var online = new MetadataFixture(
        [
            Ok("imdb", "https://www.imdb.test/title/1", ("Title", "The Film"), ("Genre", "Drama")),
            Ok("wikipedia", "https://en.wikipedia.test/wiki/Film", ("Plot", "A plot."))
        ], "imdb", "wikipedia");
        var service = new CatalogMetadataWorkflow(stack.Catalog, store, online.Manager);

        await service.EnrichAsync("entry", CancellationToken.None);

        Assert.Equal(0, capability.Calls);
        var descriptions = new AiDescriptionService(stack.Catalog, store, capability);
        var outcome = await descriptions.GenerateAsync("entry", regenerate: true, CancellationToken.None);

        Assert.False(outcome.Skipped);
        Assert.NotNull(observed);
        Assert.Contains(observed!.Parts, part => part.Kind == CatalogDescriptionService.OnlineMetadataPartKind
            && part.Text == "Title: The Film");
        Assert.Equal("entry", online.LastTarget!.Value);
        Assert.False(string.IsNullOrWhiteSpace(online.LastLanguage));
        Assert.Equal(["wikipedia"], online.LastSourceIds);
        Assert.Equal(2, online.Calls);

        var fields = Fields(store, "entry");
        Assert.Equal("The Film", fields["Title"]);
        Assert.Equal("Drama", fields["Genre"]);
        Assert.Equal("A plot.", fields["Plot"]);
        Assert.Equal("imdb, wikipedia", fields[CatalogDescriptionService.OnlineMetadataSourcesKey]);
        var record = Assert.Single(store.GetRecordsForEntry("entry"), CatalogDescriptionService.IsOnlineMetadataRecord);
        Assert.Contains("imdb.test", fields[CatalogDescriptionService.OnlineMetadataSourceUrlsKey]);
        Assert.DoesNotContain(record.Metadata
                .Where(field => field.Key != CatalogDescriptionService.OnlineMetadataSourceUrlsKey),
            field => field.Text?.Contains("imdb.test", StringComparison.Ordinal) == true);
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
        Assert.Equal("wikipedia", fields[CatalogDescriptionService.OnlineMetadataSourcesKey]);
        Assert.DoesNotContain("imdb.test", fields[CatalogDescriptionService.OnlineMetadataSourceUrlsKey]);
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
        var record = Assert.Single(store.GetRecordsForEntry("entry"), CatalogDescriptionService.IsOnlineMetadataRecord);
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

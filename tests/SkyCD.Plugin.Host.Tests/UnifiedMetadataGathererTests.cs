using SkyCD.Plugin.Host.Exceptions;
using SkyCD.TestSupport;
using DryIoc;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Indexing;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Capabilities.Indexing;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Properties;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public sealed class UnifiedMetadataGathererTests
{
    private static readonly TestFileGathererOptions Schema = new("test.unified-metadata", 1);

    [Fact]
    public async Task TheSameGathererReceivesFileLookupAndRootRequests()
    {
        var gatherer = new Gatherer();
        var fileManager = new MediaExtensionManager([
            new MediaProvider("gatherer", "1", gatherer),
            new MediaProvider("earlier", "1", new FileTitleGatherer())
        ]);
        var rootManager = new MediaRootMetadataProvider(fileManager, new IndexWorkItemSequence(fileManager, []));

        var fixturePath = Path.GetFullPath("fixture.test");
        using var fileInput = new MetadataGatheringInput { Path = fixturePath, FileName = Path.GetFileName(fixturePath) };
        var file = await fileManager.ProcessAsync(MetadataTarget.FilePath(fixturePath), fileInput,
            _ => Task.FromResult<Stream>(new MemoryStream([42])), length: 1);
        var lookup = await fileManager.FetchAsync([gatherer.SourceId], MetadataTarget.Text("Entry"), "en", new Dictionary<string, string>(),
            TimeSpan.FromSeconds(5), CancellationToken.None);
        var root = await rootManager.CaptureAsync(new MetadataGatheringInput
        {
            Path = Path.GetFullPath("root-fixture")
        }, new Dictionary<string, object?> { ["name"] = "Root", ["VolumeLabel"] = "Known label", ["Size"] = 42L }, CancellationToken.None);

        Assert.Equal("file: From an earlier file provider", Assert.Single(file, result => result.PluginId == "gatherer").Properties!["Title"]);
        Assert.Equal("lookup: Entry", lookup.Facts["Title"]);
        var rootResult = Assert.Single(root);
        Assert.Equal("root: Root", rootResult.Properties["Title"]);
        Assert.DoesNotContain("VolumeLabel", rootResult.Properties.Keys);
        Assert.Equal(gatherer.SourceId, rootResult.Capture.SchemaId);
        var track = Assert.Single(rootResult.IndexedItems);
        Assert.Equal("Track01.test", track.Name);
        Assert.Equal(42L, track.Properties!["Duration"]);
        Assert.Equal("collected track", Assert.Single(track.Results, result => result.PluginId == "gatherer").Properties!["Comment"]);
        Assert.Equal(["file", "lookup", "root"], gatherer.Operations);
    }

    [Fact]
    public async Task MediaRootGatheringUsesTheSharedExecutionDeadline()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var media = new MediaExtensionManager([new("root", "1", new BlockingRootGatherer(started, release))],
            new MediaExecutionLimits(TimeoutMilliseconds: 200));
        var root = new MediaRootMetadataProvider(media, new IndexWorkItemSequence(media, []));
        using var input = new MetadataGatheringInput { Path = Path.GetFullPath("root-fixture") };
        try
        {
            var capture = root.CaptureAsync(input, new Dictionary<string, object?>(), CancellationToken.None);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(await capture.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task FileRootLookupsAndSuggestionsShareOnePriorityQueue()
    {
        var queue = new MetadataWorkQueue(concurrency: 1);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = new List<string>();
        var root = new MediaRootMetadataProvider([
            new MediaProvider("root", "1", new BlockingRootGatherer(started, release))
        ], metadataQueue: queue);
        var file = new MediaExtensionManager([
            new MediaProvider("file", "1", new FileTitleGatherer(() => order.Add("file"))) { PriorityOverride = 10 }
        ], metadataQueue: queue);
        var suggestion = new SuggestionGatherer("supported", () => order.Add("suggestion"));
        var unsupported = new SuggestionGatherer("unsupported", () => throw new InvalidOperationException(), supported: false);
        using var services = new Container();
        services.RegisterInstance<IProvidesMetadataSuggestions>(unsupported);
        services.RegisterInstance<IProvidesMetadataSuggestions>(suggestion, ifAlreadyRegistered: IfAlreadyRegistered.AppendNotKeyed);
        var online = new MediaExtensionManager([
            new MediaProvider("lookup", "1", new LookupGatherer(() => order.Add("lookup"))) { PriorityOverride = 90 }
        ], metadataQueue: queue, resolveSuggestions: () => services.Resolve<IEnumerable<IProvidesMetadataSuggestions>>());
        var rootTask = root.CaptureAsync(new MetadataGatheringInput { Path = Path.GetFullPath("root-fixture") }, new Dictionary<string, object?>(), CancellationToken.None);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var cancel = new CancellationTokenSource();
            var fileTarget = MetadataTarget.Text("source.test");
            using var canceledInput = new MetadataGatheringInput { FileName = "source.test" };
            using var fileInput = new MetadataGatheringInput { FileName = "source.test" };
            var canceled = file.ProcessAsync(fileTarget, canceledInput,
                _ => Task.FromResult<Stream>(new MemoryStream()), cancellationToken: cancel.Token);
            var fileTask = file.ProcessAsync(fileTarget, fileInput,
                _ => Task.FromResult<Stream>(new MemoryStream()));
            var lookupTask = online.FetchAsync(["lookup"], MetadataTarget.Text("Entry"), "en", new Dictionary<string, string>(),
                TimeSpan.FromSeconds(5), CancellationToken.None);

            var suggestionTask = online.Suggestions.SuggestAsync("Entry", "application/test", new Dictionary<string, string>(),
                CancellationToken.None);

            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Empty(order);

            release.TrySetResult();
            await Task.WhenAll(rootTask, fileTask, lookupTask, suggestionTask).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(["file", "lookup", "suggestion"], order);
            Assert.Same(suggestion, Assert.Single(await suggestionTask).Provider);
        }
        finally
        {
            release.TrySetResult();
            await rootTask;
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TimedOutLookupHoldsItsSlotAndCannotRunAgainWhileOutstanding(int concurrency)
    {
        var queue = new MetadataWorkQueue(concurrency);
        var slow = new UncooperativeLookup();
        var other = new LookupGatherer(() => { });
        var manager = new MediaExtensionManager([new("slow", "1", slow), new("other", "1", other)], metadataQueue: queue);

        var first = Lookup(slow.SourceId, TimeSpan.FromSeconds(1));
        try
        {
            await slow.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty((await first.WaitAsync(TimeSpan.FromSeconds(5))).Results);

            if (concurrency == 1)
            {
                var next = Lookup(other.SourceId, TimeSpan.FromSeconds(5));
                var check = Task.Delay(TimeSpan.FromMilliseconds(150));
                Assert.Same(check, await Task.WhenAny(next, check));
                slow.Release.TrySetResult();
                Assert.Single((await next.WaitAsync(TimeSpan.FromSeconds(5))).Results);
            }
            else
            {
                var repeated = await Lookup(slow.SourceId, TimeSpan.FromSeconds(5)).WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Empty(repeated.Results);
                Assert.Equal(1, slow.Calls);
                Assert.Single((await Lookup(other.SourceId, TimeSpan.FromSeconds(5))).Results);
            }
        }
        finally
        {
            slow.Release.TrySetResult();
        }

        Task<(IReadOnlyDictionary<string, string> Facts, IReadOnlyList<MetadataGatheringResult> Results,
            IReadOnlyDictionary<string, string> CollectedProperties)> Lookup(string source, TimeSpan timeout) =>
            manager.FetchAsync([source], MetadataTarget.Text("Entry"), "en", new Dictionary<string, string>(),
                timeout, CancellationToken.None);
    }

    private sealed class UncooperativeLookup : IMetadataGatherer
    {
        public string SourceId => "slow";
        public string DisplayName => "Slow lookup";
        public int Calls { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, CancellationToken cancellationToken)
        {
            Calls++;
            Started.TrySetResult();
            await Release.Task;
            properties["Title"] = "Too late";
            return MetadataGatheringResult.Success(SourceId);
        }
    }

    [Fact]
    public async Task GathererCanAwaitAnotherLookupOnTheSameQueue()
    {
        var queue = new MetadataWorkQueue(concurrency: 1);
        var nestedSource = new LookupGatherer(() => { });
        var nested = new MediaExtensionManager([new("nested", "1", nestedSource)], metadataQueue: queue);
        var outer = new MediaExtensionManager([
            new("outer", "1", new NestedLookupGatherer(nested))
        ], metadataQueue: queue);

        var results = await outer.FetchAsync(["outer"], MetadataTarget.Text("Entry"), "en", new Dictionary<string, string>(),
            TimeSpan.FromSeconds(5), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(Assert.Single(results.Results).Skipped);
    }

    [Fact]
    public async Task APathCallbackCanReadMetadataWithoutOpeningTheFileData()
    {
        var gatherer = new Gatherer();
        var manager = new MediaExtensionManager([new("gatherer", "1", gatherer)]);
        var properties = new PropertiesCollection { ["Title"] = "Known title" };
        var fixturePath = Path.GetFullPath("fixture.test");
        using var input = new MetadataGatheringInput { Path = fixturePath, FileName = Path.GetFileName(fixturePath) };
        var results = await manager.ProcessAsync(MetadataTarget.FilePath(fixturePath), input,
            _ => throw new InvalidOperationException(), properties);

        Assert.Equal("file: Known title", Assert.Single(results).Properties!["Title"]);
        Assert.Equal("file: Known title", properties["Title"]);
        using var pathlessInput = new MetadataGatheringInput { FileName = "fixture.test" };
        var pathless = await manager.ProcessAsync(MetadataTarget.Text("fixture.test"), pathlessInput,
            _ => throw new InvalidOperationException());
        Assert.Empty(pathless);
        Assert.Equal(["file"], gatherer.Operations);
    }

    [Fact]
    public async Task GathererReadsBoundedDataFromAnIndexContributionWithoutALocalPath()
    {
        var gatherer = new IndexAndFileGatherer();
        var manager = new MediaExtensionManager([new("gatherer", "1", gatherer)],
            limits: new MediaExecutionLimits(SourceBytes: 2));
        var sequence = new IndexWorkItemSequence(manager, [gatherer]);
        var indexed = await sequence.ProcessAsync(new IndexWorkItemRequest
        {
            FileName = "fixture.archive",
            OpenSource = _ => Task.FromResult<Stream>(new MemoryStream())
        });

        var item = Assert.Single(indexed);
        Assert.Equal("entry.test", item.Name);
        Assert.Equal("42", Assert.Single(item.Results).Properties!["Title"]);
        Assert.True(gatherer.Disposed);
    }

    private sealed class IndexAndFileGatherer : IMetadataGatherer
    {
        public string SourceId => "index-file";
        public string DisplayName => "Index and file";
        private TestFileGathererOptions FileOutput => Schema with { Extensions = [".test"] };
        public IReadOnlyList<string> SupportedExtensions => FileOutput.Extensions;
        public IReadOnlyList<string> SupportedContentTypes => FileOutput.ContentTypes;
        public int GatheringPriority => FileOutput.Priority;
        public bool IsOptIn => FileOutput.IsOptIn;
        public bool Disposed { get; private set; }

        public bool IsSupported(MetadataGatheringInput input) =>
            input.IndexSource is not null || input.FileExtension == "test";

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken) => throw new InvalidOperationException();

        public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            Assert.Equal(MetadataTargetKind.Text, target.Kind);
            if (input.IndexSource is { } request)
            {
                Assert.Equal(request.FileName, target.Value);
                Assert.IsAssignableFrom<IIndexWorkItemQueue>(input.IndexQueue).Enqueue(new IndexWorkItemSet([
                    new("entry.test", 3, _ => Task.FromResult<Stream>(new MemoryStream([42, 0, 0])))
                ], () =>
                {
                    Disposed = true;
                    return ValueTask.CompletedTask;
                }));
                return MetadataGatheringResult.Success(SourceId);
            }

            Assert.Equal("test", input.FileExtension);
            using var range = input.OpenFileStream(0, 2);
            var bytes = new byte[2];
            await range.ReadExactlyAsync(bytes, cancellationToken);
            if (bytes[0] != 42) return MetadataGatheringResult.Skip(SourceId);

            await Assert.ThrowsAsync<MediaLimitExceededException>(
                () => input.Stream.ReadAsync(new byte[1], cancellationToken).AsTask());
            properties["Title"] = bytes[0].ToString();
            return MetadataGatheringResult.Success(SourceId);
        }
    }

    private sealed class NestedLookupGatherer(MediaExtensionManager nested) : IMetadataGatherer
    {
        public string SourceId => "outer";
        public string DisplayName => "Outer lookup";

        public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            var result = await nested.FetchAsync(["lookup"], target, "en", new Dictionary<string, string>(),
                TimeSpan.FromSeconds(5), cancellationToken);
            Assert.False(Assert.Single(result.Results).Skipped);
            foreach (var (key, value) in result.Facts) properties[key] = value;
            return MetadataGatheringResult.Success(SourceId);
        }
    }

    private sealed class BlockingRootGatherer(TaskCompletionSource started, TaskCompletionSource release)
        : IMetadataGatherer
    {
        public string SourceId => "root";
        public string DisplayName => "Root";
        public bool IsSupported(MetadataGatheringInput input) => input.FileName is null && input.Path is not null;

        public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, CancellationToken cancellationToken)
        {
            started.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return MetadataGatheringResult.Skip(SourceId);
        }
    }

    private sealed class SuggestionGatherer(string id, Action invoke, bool supported = true) : IProvidesMetadataSuggestions
    {
        public string SourceId => id;
        public string DisplayName => "Suggestion";
        public int GatheringPriority => 50;
        public bool IsSupported(MetadataGatheringInput input) => supported && input.MimeType == "application/test";
        public string ProviderIdProperty => "TestId";

        public Task<IReadOnlyList<OnlineMetadataCandidate>> SuggestAsync(string fileName,
            IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
        {
            invoke();
            return Task.FromResult<IReadOnlyList<OnlineMetadataCandidate>>([]);
        }

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken) => Task.FromResult(MetadataGatheringResult.Skip(SourceId));
    }

    private sealed class LookupGatherer(Action invoke) : IMetadataGatherer
    {
        public string SourceId => "lookup";
        public string DisplayName => "Lookup";
        public bool IsSupported(MetadataGatheringInput input) => input.FileName is null;

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            invoke();
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }

    private sealed class Gatherer : IMetadataGatherer
    {
        public string SourceId => "gatherer";
        public string DisplayName => "Test gatherer";
        private TestFileGathererOptions FileOutput => Schema with { Extensions = [".test"], Priority = 10 };
        public IReadOnlyList<string> SupportedExtensions => FileOutput.Extensions;
        public IReadOnlyList<string> SupportedContentTypes => FileOutput.ContentTypes;
        public int GatheringPriority => FileOutput.Priority;
        public bool IsOptIn => FileOutput.IsOptIn;
        public List<string> Operations { get; } = [];

        public bool IsSupported(MetadataGatheringInput input) =>
            input.FileName is null ||
            (input.FileExtension == "test" && input.Path is { } path && Path.IsPathFullyQualified(path)) ||
            input.FileName == "Track01.test";

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken) => throw new InvalidOperationException();

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            if (target.Kind == MetadataTargetKind.FilePath && input.FileName is not null)
            {
                Operations.Add("file");
                Assert.Equal(Path.GetFullPath("fixture.test"), target.Value);
                Assert.Equal("test", input.FileExtension);
                properties["Title"] = "file: " + properties["Title"];
                return Task.FromResult(MetadataGatheringResult.Success(SourceId));
            }

            if (input.Path is not null && input.FileName is null)
            {
                Operations.Add("root");
                Assert.Equal("Known label", properties["VolumeLabel"]);
                Assert.Equal(42L, properties["Size"]);
                properties["Title"] = "root: " + properties["name"];
                input.IndexQueue!.Enqueue(new IndexWorkItemSet([
                    new IndexWorkItem("Track01.test", 0, static _ => Task.FromResult(Stream.Null))
                    {
                        Properties = new Dictionary<string, object> { ["Duration"] = 42L }
                    }
                ]));
                return Task.FromResult(MetadataGatheringResult.Success(SourceId));
            }

            if (input.FileName == "Track01.test")
            {
                Assert.Equal(42L, properties["Duration"]);
                properties["Comment"] = "collected track";
                return Task.FromResult(MetadataGatheringResult.Success(SourceId));
            }

            Operations.Add("lookup");
            properties["Title"] = "lookup: " + target.Value;
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }

    private sealed class FileTitleGatherer(Action? invoke = null) : IMetadataGatherer
    {
        public string SourceId => "earlier";
        public string DisplayName => "Earlier file provider";
        private TestFileGathererOptions FileOutput => Schema with { SchemaId = "test.earlier", Extensions = [".test"], Priority = 90 };
        public IReadOnlyList<string> SupportedExtensions => FileOutput.Extensions;
        public IReadOnlyList<string> SupportedContentTypes => FileOutput.ContentTypes;
        public int GatheringPriority => FileOutput.Priority;
        public bool IsOptIn => FileOutput.IsOptIn;

        public bool IsSupported(MetadataGatheringInput input) =>
            input.FileExtension == "test";

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            invoke?.Invoke();
            properties["Title"] = "From an earlier file provider";
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }
}

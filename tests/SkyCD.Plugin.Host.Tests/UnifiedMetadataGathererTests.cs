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
using SkyCD.SDK.Capabilities.Properties;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public sealed class UnifiedMetadataGathererTests
{
    private static readonly FileMetadataOutput Schema = new("test.unified-metadata", 1,
        ["Title"]);

    [Fact]
    public async Task TheSameGathererReceivesFileLookupAndRootRequests()
    {
        var gatherer = new Gatherer();
        var fileManager = new MediaExtensionManager([
            new MediaProvider("gatherer", "1", gatherer),
            new MediaProvider("earlier", "1", new FileTitleGatherer())
        ]);
        var lookupManager = new OnlineMetadataExtensionManager([new("gatherer", "1", gatherer)]);
        var rootManager = new MediaTargetExtensionManager([new("gatherer", "1", gatherer)]);

        var file = await fileManager.ProcessAsync(new MediaScanItem(".test", null, 1),
            _ => Task.FromResult<Stream>(new MemoryStream([42])), sourcePath: Path.GetFullPath("fixture.test"));
        var lookup = await lookupManager.FetchAsync([gatherer.SourceId], new OnlineMetadataRequest("Entry", null, "en"),
            TimeSpan.FromSeconds(5), CancellationToken.None);
        var root = await rootManager.CaptureAsync(new MediaTarget(MediaTargetKind.Volume, Name: "Root",
            Facts: new Dictionary<string, string?> { ["VolumeLabel"] = "Known label" }), CancellationToken.None);

        Assert.Equal("file: From an earlier file provider", Assert.Single(file, result => result.PluginId == "gatherer").Properties!["Title"]);
        Assert.Equal("lookup: Entry", lookup.Facts["Title"]);
        var rootResult = Assert.Single(root);
        Assert.Equal("root: Root", rootResult.Properties["Title"]);
        Assert.DoesNotContain("VolumeLabel", rootResult.Properties.Keys);
        Assert.Equal(gatherer.TargetSchemaId, rootResult.Capture.SchemaId);
        Assert.Equal(gatherer.PartSchemaId, rootResult.Capture.PartSchemaId);
        Assert.Equal(gatherer.PartSchemaVersion, rootResult.Capture.PartSchemaVersion);
        Assert.Equal("s", rootResult.Capture.PartUnits!["Duration"]);
        var part = Assert.Single(rootResult.Capture.Parts!);
        Assert.Equal(1, part.Number);
        Assert.Equal(42L, part.Properties["Duration"]);
        Assert.Equal(["file", "lookup", "root"], gatherer.Operations);
    }

    [Fact]
    public async Task FileRootAndLookupWorkShareOnePriorityQueue()
    {
        var queue = new MetadataWorkQueue(concurrency: 1);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = new List<string>();
        var root = new MediaTargetExtensionManager([
            new MediaTargetProvider("root", "1", new BlockingRootGatherer(started, release))
        ], metadataQueue: queue);
        var file = new MediaExtensionManager([
            new MediaProvider("file", "1", new FileTitleGatherer(() => order.Add("file"))) { PriorityOverride = 10 }
        ], metadataQueue: queue);
        var lookup = new OnlineMetadataExtensionManager([
            new OnlineMetadataProvider("lookup", "1", new LookupGatherer(() => order.Add("lookup"))) { Priority = 90 }
        ], metadataQueue: queue);
        var rootTask = root.CaptureAsync(new MediaTarget(MediaTargetKind.Volume, Name: "Root"), CancellationToken.None);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var cancel = new CancellationTokenSource();
            var canceled = file.ProcessAsync(new MediaScanItem(".test", null, 0),
                _ => Task.FromResult<Stream>(new MemoryStream()), cancellationToken: cancel.Token);
            var fileTask = file.ProcessAsync(new MediaScanItem(".test", null, 0),
                _ => Task.FromResult<Stream>(new MemoryStream()));
            var lookupTask = lookup.FetchAsync(["lookup"], new OnlineMetadataRequest("Entry", null, "en"),
                TimeSpan.FromSeconds(5), CancellationToken.None);

            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Empty(order);

            release.TrySetResult();
            await Task.WhenAll(rootTask, fileTask, lookupTask).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(["lookup", "file"], order);
        }
        finally
        {
            release.TrySetResult();
            await rootTask;
        }
    }

    [Fact]
    public async Task GathererCanAwaitAnotherLookupOnTheSameQueue()
    {
        var queue = new MetadataWorkQueue(concurrency: 1);
        var nestedSource = new LookupGatherer(() => { });
        var nested = new OnlineMetadataExtensionManager([new("nested", "1", nestedSource)], metadataQueue: queue);
        var outer = new OnlineMetadataExtensionManager([
            new("outer", "1", new NestedLookupGatherer(nested))
        ], metadataQueue: queue);

        var results = await outer.FetchAsync(["outer"], new OnlineMetadataRequest("Entry", null, "en"),
            TimeSpan.FromSeconds(5), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(Assert.Single(results.Results).Succeeded);
    }

    [Fact]
    public async Task APathCallbackCanReadMetadataWithoutOpeningTheFileData()
    {
        var gatherer = new Gatherer();
        var manager = new MediaExtensionManager([new("gatherer", "1", gatherer)]);
        var item = new MediaScanItem(".test", null, 0)
        {
            Properties = new PropertiesCollection { ["Title"] = "Known title" }
        };

        var results = await manager.ProcessAsync(item, _ => throw new InvalidOperationException(),
            sourcePath: Path.GetFullPath("fixture.test"));

        Assert.Equal("file: Known title", Assert.Single(results).Properties!["Title"]);
        Assert.Equal("file: Known title", item.Properties["Title"]);
        var pathless = await manager.ProcessAsync(item, _ => throw new InvalidOperationException());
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
        public MetadataGatheringScope Scopes => MetadataGatheringScope.Index | MetadataGatheringScope.File;
        private FileMetadataOutput FileOutput => Schema with { Extensions = [".test"] };
        public IReadOnlyList<string> FileExtensions => FileOutput.Extensions;
        public IReadOnlyList<string> FileContentTypes => FileOutput.ContentTypes;
        public int FilePriority => FileOutput.Priority;
        public bool IsFileOptIn => FileOutput.IsOptIn;
        public string OutputSchemaId => FileOutput.SchemaId;
        public int OutputSchemaVersion => FileOutput.SchemaVersion;
        public IReadOnlyList<string> OutputPropertyKeys => FileOutput.PropertyKeys;
        public IReadOnlyDictionary<string, string>? OutputUnits => FileOutput.Units;
        public bool Disposed { get; private set; }

        public bool IsSupported(MetadataTarget target, MetadataGatheringInput input, IDictionary<string, object> properties) =>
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

    private sealed class NestedLookupGatherer(OnlineMetadataExtensionManager nested) : IMetadataGatherer
    {
        public string SourceId => "outer";
        public string DisplayName => "Outer lookup";

        public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            var result = await nested.FetchAsync(["lookup"], new OnlineMetadataRequest(target.Value, null, "en"),
                TimeSpan.FromSeconds(5), cancellationToken);
            Assert.True(Assert.Single(result.Results).Succeeded);
            foreach (var (key, value) in result.Facts) properties[key] = value;
            return MetadataGatheringResult.Success(SourceId);
        }
    }

    private sealed class BlockingRootGatherer(TaskCompletionSource started, TaskCompletionSource release)
        : IMetadataGatherer
    {
        public string SourceId => "root";
        public string DisplayName => "Root";
        public MetadataGatheringScope Scopes => MetadataGatheringScope.Target;

        public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, CancellationToken cancellationToken)
        {
            started.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return MetadataGatheringResult.Skip(SourceId);
        }
    }

    private sealed class LookupGatherer(Action invoke) : IMetadataGatherer
    {
        public string SourceId => "lookup";
        public string DisplayName => "Lookup";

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
        public MetadataGatheringScope Scopes =>
            MetadataGatheringScope.File | MetadataGatheringScope.Lookup | MetadataGatheringScope.Target;
        private FileMetadataOutput FileOutput => Schema with { Extensions = [".test"], Priority = 10 };
        public IReadOnlyList<string> FileExtensions => FileOutput.Extensions;
        public IReadOnlyList<string> FileContentTypes => FileOutput.ContentTypes;
        public int FilePriority => FileOutput.Priority;
        public bool IsFileOptIn => FileOutput.IsOptIn;
        public string OutputSchemaId => FileOutput.SchemaId;
        public int OutputSchemaVersion => FileOutput.SchemaVersion;
        public IReadOnlyList<string> OutputPropertyKeys => FileOutput.PropertyKeys;
        public IReadOnlyDictionary<string, string>? OutputUnits => FileOutput.Units;
        public string TargetSchemaId => Schema.SchemaId;
        public int TargetSchemaVersion => Schema.SchemaVersion;
        public IReadOnlyList<string> TargetPropertyKeys => Schema.PropertyKeys;
        public IReadOnlyDictionary<string, string>? TargetUnits => Schema.Units;
        public string PartSchemaId => "test.track";
        public int PartSchemaVersion => 2;
        public IReadOnlyList<string> PartPropertyKeys => ["Duration"];
        public IReadOnlyDictionary<string, string> PartUnits => new Dictionary<string, string> { ["Duration"] = "s" };
        public List<string> Operations { get; } = [];

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken) => throw new InvalidOperationException();

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            if (target.Kind == MetadataTargetKind.FilePath)
            {
                Operations.Add("file");
                Assert.Equal(Path.GetFullPath("fixture.test"), target.Value);
                Assert.Equal("test", input.FileExtension);
                properties["Title"] = "file: " + properties["Title"];
                return Task.FromResult(MetadataGatheringResult.Success(SourceId));
            }

            if (properties.TryGetValue("MediaKind", out var mediaKind))
            {
                Operations.Add("root");
                Assert.Equal("Volume", mediaKind);
                Assert.Equal("Known label", properties["VolumeLabel"]);
                properties["Title"] = "root: " + target.Value;
                return Task.FromResult(MetadataGatheringResult.Success(SourceId) with
                {
                    TargetParts = [new MediaTargetPart(1, new Dictionary<string, object> { ["Duration"] = 42L })]
                });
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
        public MetadataGatheringScope Scopes => MetadataGatheringScope.File;
        private FileMetadataOutput FileOutput => Schema with { SchemaId = "test.earlier", Extensions = [".test"], Priority = 90 };
        public IReadOnlyList<string> FileExtensions => FileOutput.Extensions;
        public IReadOnlyList<string> FileContentTypes => FileOutput.ContentTypes;
        public int FilePriority => FileOutput.Priority;
        public bool IsFileOptIn => FileOutput.IsOptIn;
        public string OutputSchemaId => FileOutput.SchemaId;
        public int OutputSchemaVersion => FileOutput.SchemaVersion;
        public IReadOnlyList<string> OutputPropertyKeys => FileOutput.PropertyKeys;
        public IReadOnlyDictionary<string, string>? OutputUnits => FileOutput.Units;

        public bool IsSupported(MetadataTarget target, MetadataGatheringInput input, IDictionary<string, object> properties) =>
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

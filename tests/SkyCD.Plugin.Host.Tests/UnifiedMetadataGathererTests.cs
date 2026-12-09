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
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public sealed class UnifiedMetadataGathererTests
{
    private static readonly MediaMetadataSchema Schema = new("test.unified-metadata", 1,
        [new("Title", MediaMetadataType.Text)]);

    [Fact]
    public async Task TheSameGathererReceivesFileLookupAndRootRequests()
    {
        var gatherer = new Gatherer();
        var fileManager = new MediaExtensionManager([
            new MediaProvider("gatherer", "1", gatherer),
            new MediaProvider("legacy", "1", new LegacyFileGatherer())
        ]);
        var lookupManager = new OnlineMetadataExtensionManager([new("gatherer", "1", gatherer)]);
        var rootManager = new MediaTargetExtensionManager([new("gatherer", "1", gatherer)]);

        var file = await fileManager.ProcessAsync(new MediaItem(".test", null, 1),
            _ => Task.FromResult<Stream>(new MemoryStream([42])), sourcePath: Path.GetFullPath("fixture.test"));
        var lookup = await lookupManager.FetchAsync([gatherer.SourceId], new OnlineMetadataRequest("Entry", null, "en"),
            TimeSpan.FromSeconds(5), CancellationToken.None);
        var root = await rootManager.CaptureAsync(new MediaTarget(MediaTargetKind.Volume, Name: "Root",
            Facts: new Dictionary<string, string?> { ["VolumeLabel"] = "Known label" }), CancellationToken.None);

        Assert.Equal("file: From an earlier file provider", Assert.Single(file.Where(result => result.PluginId == "gatherer")
            .SelectMany(result => result.Metadata!.Values)).Text);
        Assert.Equal("lookup: Entry", lookup.Facts["Title"]);
        Assert.Equal("root: Root", Assert.Single(Assert.Single(root).Capture.Values).Text);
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
            new MediaProvider("file", "1", new LegacyFileGatherer(() => order.Add("file"))) { PriorityOverride = 10 }
        ], metadataQueue: queue);
        var lookup = new OnlineMetadataExtensionManager([
            new OnlineMetadataProvider("lookup", "1", new LookupGatherer(() => order.Add("lookup"))) { Priority = 90 }
        ], metadataQueue: queue);
        var rootTask = root.CaptureAsync(new MediaTarget(MediaTargetKind.Volume, Name: "Root"), CancellationToken.None);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var cancel = new CancellationTokenSource();
            var canceled = file.ProcessAsync(new MediaItem(".test", null, 0),
                _ => Task.FromResult<Stream>(new MemoryStream()), cancellationToken: cancel.Token);
            var fileTask = file.ProcessAsync(new MediaItem(".test", null, 0),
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
        var item = new MediaItem(".test", null, 0)
        {
            Properties = new Dictionary<string, string> { ["Title"] = "Known title" }
        };

        var results = await manager.ProcessAsync(item, _ => throw new InvalidOperationException(),
            sourcePath: Path.GetFullPath("fixture.test"));

        Assert.Equal("file: Known title", Assert.Single(Assert.Single(results).Metadata!.Values).Text);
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
        Assert.Equal("42", Assert.Single(Assert.Single(item.Results).Metadata!.Values).Text);
        Assert.True(gatherer.Disposed);
    }

    private sealed class IndexAndFileGatherer : IMetadataGatherer, IMediaFormatProbe
    {
        public string SourceId => "index-file";
        public string DisplayName => "Index and file";
        public MetadataGatheringScope Scopes => MetadataGatheringScope.Index | MetadataGatheringScope.File;
        public MediaDescriptor FileDescriptor => new([".test"], [], Schema);
        public bool Disposed { get; private set; }

        public bool IsSupported(MetadataTarget target, MetadataGatheringInput input) =>
            input.IndexSource is not null || input.FileSource is not null;

        public async ValueTask<bool> CanHandleAsync(MediaItem item, IMediaSource source, CancellationToken cancellationToken) =>
            (await source.ReadAsync(0, 1, cancellationToken)).ToArray()[0] == 42;

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, string> properties,
            CancellationToken cancellationToken) => throw new InvalidOperationException();

        public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, string> properties,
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
                return MetadataGatheringResult.Success(SourceId, null, new Dictionary<string, string>());
            }

            Assert.Equal(".test", input.File!.Extension);
            var source = Assert.IsAssignableFrom<IMediaSource>(input.FileSource);
            Assert.Equal(2, source.RemainingReadBytes);
            var bytes = await source.ReadAsync(0, 2, cancellationToken);
            Assert.Equal(0, source.RemainingReadBytes);
            return MetadataGatheringResult.Success(SourceId, null, new Dictionary<string, string>()) with
            {
                Extraction = new MediaExtractionResult([new("Title", MediaMetadataType.Text, Text: bytes.ToArray()[0].ToString())])
            };
        }
    }

    private sealed class NestedLookupGatherer(OnlineMetadataExtensionManager nested) : IMetadataGatherer
    {
        public string SourceId => "outer";
        public string DisplayName => "Outer lookup";

        public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, string> properties,
            CancellationToken cancellationToken)
        {
            var result = await nested.FetchAsync(["lookup"], new OnlineMetadataRequest(target.Value, null, "en"),
                TimeSpan.FromSeconds(5), cancellationToken);
            Assert.True(Assert.Single(result.Results).Succeeded);
            return MetadataGatheringResult.Success(SourceId, null, result.Facts);
        }
    }

    private sealed class BlockingRootGatherer(TaskCompletionSource started, TaskCompletionSource release)
        : IMediaTargetMetadataCapability
    {
        public MediaTargetDescriptor Descriptor => new();
        public bool Supports(MediaTarget target) => true;

        public async Task<MediaTargetCapture?> CaptureAsync(MediaTarget target, IProgress<MediaProgress>? progress,
            CancellationToken cancellationToken)
        {
            started.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return null;
        }
    }

    private sealed class LookupGatherer(Action invoke) : IMetadataGatherer
    {
        public string SourceId => "lookup";
        public string DisplayName => "Lookup";

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, string> properties,
            CancellationToken cancellationToken)
        {
            invoke();
            return Task.FromResult(MetadataGatheringResult.Success(SourceId, null, new Dictionary<string, string>()));
        }
    }

    private sealed class Gatherer : IMetadataGatherer
    {
        public string SourceId => "gatherer";
        public string DisplayName => "Test gatherer";
        public MetadataGatheringScope Scopes =>
            MetadataGatheringScope.File | MetadataGatheringScope.Lookup | MetadataGatheringScope.Target;
        public MediaDescriptor FileDescriptor => new([".test"], [], Schema, Priority: 10);
        public MediaTargetDescriptor TargetDescriptor => new();
        public List<string> Operations { get; } = [];

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, string> properties,
            CancellationToken cancellationToken)
        {
            if (target.Kind == MetadataTargetKind.FilePath)
            {
                Operations.Add("file");
                Assert.Equal(Path.GetFullPath("fixture.test"), target.Value);
                Assert.Equal(".test", properties["Extension"]);
                return Task.FromResult(MetadataGatheringResult.Success(SourceId, null, new Dictionary<string, string>())
                    with
                {
                    Extraction = new MediaExtractionResult([
                            new("Title", MediaMetadataType.Text, Text: "file: " + properties["Title"])
                        ])
                });
            }

            if (properties.TryGetValue("MediaKind", out var mediaKind))
            {
                Operations.Add("root");
                Assert.Equal("Volume", mediaKind);
                Assert.Equal("Known label", properties["VolumeLabel"]);
                return Task.FromResult(MetadataGatheringResult.Success(SourceId, null, new Dictionary<string, string>())
                    with
                {
                    TargetCapture = new MediaTargetCapture(Schema,
                            [new("Title", MediaMetadataType.Text, Text: "root: " + target.Value)])
                });
            }

            Operations.Add("lookup");
            return Task.FromResult(MetadataGatheringResult.Success(SourceId, null,
                new Dictionary<string, string> { ["Title"] = "lookup: " + target.Value }));
        }
    }

    private sealed class LegacyFileGatherer(Action? invoke = null) : IMediaMetadataCapability
    {
        public MediaDescriptor Descriptor => new([".test"], [], Schema with { Id = "test.legacy" }, Priority: 90);

        public Task<MediaExtractionResult> ExtractAsync(MediaItem item, IMediaSource source,
            IProgress<MediaProgress>? progress, CancellationToken cancellationToken)
        {
            invoke?.Invoke();
            return Task.FromResult(new MediaExtractionResult([
                new("Title", MediaMetadataType.Text, Text: "From an earlier file provider")
            ]));
        }
    }
}

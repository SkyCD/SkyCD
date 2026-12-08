using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Media;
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

    private sealed class LegacyFileGatherer : IMediaMetadataCapability
    {
        public MediaDescriptor Descriptor => new([".test"], [], Schema with { Id = "test.legacy" }, Priority: 90);

        public Task<MediaExtractionResult> ExtractAsync(MediaItem item, IMediaSource source,
            IProgress<MediaProgress>? progress, CancellationToken cancellationToken) =>
            Task.FromResult(new MediaExtractionResult([
                new("Title", MediaMetadataType.Text, Text: "From an earlier file provider")
            ]));
    }
}

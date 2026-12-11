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

public sealed class MetadataProviderPriorityTests
{
    [Fact]
    public async Task FileMetadataUsesPluginPriorityForInvocationAndResults()
    {
        var invoked = new List<string>();
        var manager = new MediaExtensionManager([
            new MediaProvider("a", "1", new StreamMetadata(() => invoked.Add("a"))),
            new MediaProvider("z", "1", new LocalMetadata(() => invoked.Add("z")))
            {
                PriorityOverride = 100
            }]);
        var item = new MediaScanItem(".test", null, 0);

        var resolved = manager.ResolveProviders(item);
        var captured = await manager.ProcessAsync(item, _ => Task.FromResult<Stream>(new MemoryStream()),
            sourcePath: Path.GetFullPath("file.test"));

        Assert.Equal(["z", "a"], invoked);
        Assert.Equal(["z", "a"], captured.Select(result => result.PluginId));
        Assert.Equal([100, 20], resolved.Select(provider => provider.Priority));
    }

    [Fact]
    public async Task FileGathererReceivesPropertiesFromHigherPriorityPathGatherer()
    {
        var manager = new MediaExtensionManager([
            new MediaProvider("stream", "1", new StreamMetadata(() => { }, properties =>
            {
                Assert.Equal("tt0133093", properties["ImdbId"]);
                Assert.Equal("The Matrix", properties["Title"]);
            })),
            new MediaProvider("path", "1", new LocalMetadata(() => { }, "tt0133093",
                properties => properties["Title"] = "The Matrix"))
            {
                PriorityOverride = 100
            }]);

        var results = await manager.ProcessAsync(new MediaScanItem(".test", null, 0),
            _ => Task.FromResult<Stream>(new MemoryStream()), sourcePath: Path.GetFullPath("file.test"));

        Assert.Equal(2, results.Count);
        Assert.All(results, result => Assert.False(result.Failed));
    }

    private static FileMetadataOutput Descriptor(int priority) =>
        new FileMetadataOutput("test.priority", 1, ["ImdbId"]) { Extensions = [".test"], Priority = priority };

    private sealed class StreamMetadata(Action onExtract, Action<IDictionary<string, object>>? inspect = null)
        : IMetadataGatherer
    {
        public string SourceId => "stream";
        public string DisplayName => "Stream";
        public MetadataGatheringScope Scopes => MetadataGatheringScope.File;
        private FileMetadataOutput FileOutput => Descriptor(20);
        public IReadOnlyList<string> SupportedExtensions => FileOutput.Extensions;
        public IReadOnlyList<string> SupportedContentTypes => FileOutput.ContentTypes;
        public int GatheringPriority => FileOutput.Priority;
        public bool IsOptIn => FileOutput.IsOptIn;
        public string OutputSchemaId => FileOutput.SchemaId;
        public int OutputSchemaVersion => FileOutput.SchemaVersion;
        public IReadOnlyList<string> OutputPropertyKeys => FileOutput.PropertyKeys;
        public IReadOnlyDictionary<string, string>? OutputUnits => FileOutput.Units;

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            onExtract();
            inspect?.Invoke(properties);
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }

    private sealed class LocalMetadata(Action onExtract, string? id = null,
        Action<IDictionary<string, object>>? edit = null) : IMetadataGatherer
    {
        public string SourceId => "path";
        public string DisplayName => "Path";
        public MetadataGatheringScope Scopes => MetadataGatheringScope.File;
        private FileMetadataOutput FileOutput => Descriptor(-10);
        public IReadOnlyList<string> SupportedExtensions => FileOutput.Extensions;
        public IReadOnlyList<string> SupportedContentTypes => FileOutput.ContentTypes;
        public int GatheringPriority => FileOutput.Priority;
        public bool IsOptIn => FileOutput.IsOptIn;
        public string OutputSchemaId => FileOutput.SchemaId;
        public int OutputSchemaVersion => FileOutput.SchemaVersion;
        public IReadOnlyList<string> OutputPropertyKeys => FileOutput.PropertyKeys;
        public IReadOnlyDictionary<string, string>? OutputUnits => FileOutput.Units;

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            Assert.Equal(MetadataTargetKind.FilePath, target.Kind);
            onExtract();
            edit?.Invoke(properties);
            if (id is not null) properties["ImdbId"] = id;
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }
}

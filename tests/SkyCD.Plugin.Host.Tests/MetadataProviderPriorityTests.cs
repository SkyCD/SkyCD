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
        var item = new MediaItem(".test", null, 0);

        var resolved = manager.ResolveProviders(item);
        var captured = await manager.ProcessAsync(item, _ => Task.FromResult<Stream>(new MemoryStream()),
            sourcePath: "file.test");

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

        var results = await manager.ProcessAsync(new MediaItem(".test", null, 0),
            _ => Task.FromResult<Stream>(new MemoryStream()), sourcePath: "file.test");

        Assert.Equal(2, results.Count);
        Assert.All(results, result => Assert.False(result.Failed));
    }

    private static MediaDescriptor Descriptor(int priority) =>
        new([".test"], [], new MediaMetadataSchema("test.priority", 1, [new("ImdbId", MediaMetadataType.Text)]), Priority: priority);

    private sealed class StreamMetadata(Action onExtract, Action<IDictionary<string, string>>? inspect = null) : IMediaMetadataCapability
    {
        public MediaDescriptor Descriptor => MetadataProviderPriorityTests.Descriptor(20);

        public Task<MediaExtractionResult> ExtractAsync(MediaItem item, IMediaSource source,
            IProgress<MediaProgress>? progress, CancellationToken cancellationToken)
        {
            onExtract();
            inspect?.Invoke(item.Properties);
            return Task.FromResult(new MediaExtractionResult([]));
        }
    }

    private sealed class LocalMetadata(Action onExtract, string? id = null,
        Action<IDictionary<string, string>>? edit = null) : ILocalMediaMetadataCapability
    {
        public MediaDescriptor Descriptor => MetadataProviderPriorityTests.Descriptor(-10);

        public Task<MediaExtractionResult> ExtractAsync(LocalMediaContext context,
            IProgress<MediaProgress>? progress, CancellationToken cancellationToken)
        {
            onExtract();
            edit?.Invoke(context.Properties);
            return Task.FromResult(new MediaExtractionResult(id is null ? [] : [new("ImdbId", MediaMetadataType.Text, Text: id)]));
        }
    }
}

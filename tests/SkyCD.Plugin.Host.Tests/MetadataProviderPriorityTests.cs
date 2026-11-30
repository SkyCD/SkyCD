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

    private static MediaDescriptor Descriptor(int priority) =>
        new([".test"], [], new MediaMetadataSchema("test.priority", 1, []), Priority: priority);

    private sealed class StreamMetadata(Action onExtract) : IMediaMetadataCapability
    {
        public MediaDescriptor Descriptor => MetadataProviderPriorityTests.Descriptor(20);

        public Task<MediaExtractionResult> ExtractAsync(MediaItem item, IMediaSource source,
            IProgress<MediaProgress>? progress, CancellationToken cancellationToken)
        {
            onExtract();
            return Task.FromResult(new MediaExtractionResult([]));
        }
    }

    private sealed class LocalMetadata(Action onExtract) : ILocalMediaMetadataCapability
    {
        public MediaDescriptor Descriptor => MetadataProviderPriorityTests.Descriptor(-10);

        public Task<MediaExtractionResult> ExtractAsync(LocalMediaContext context,
            IProgress<MediaProgress>? progress, CancellationToken cancellationToken)
        {
            onExtract();
            return Task.FromResult(new MediaExtractionResult([]));
        }
    }
}

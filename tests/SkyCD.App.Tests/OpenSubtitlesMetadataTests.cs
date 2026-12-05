using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Metadata.OpenSubtitles;
using SkyCD.SDK.Capabilities.Media;
using Xunit;

namespace SkyCD.App.Tests;

[Trait("HostPlugin", "SkyCD.Plugin.Metadata.OpenSubtitles")]
public sealed class OpenSubtitlesMetadataTests
{
    [Theory]
    [InlineData(null, "key", true, false)]
    [InlineData("application/octet-stream", "key", true, false)]
    [InlineData("audio/mp4", "key", true, false)]
    [InlineData("video/mp4", null, true, false)]
    [InlineData("video/mp4", "key", false, false)]
    [InlineData("video/mp4", "key", true, true)]
    public async Task Fetch_OnlyReadsEligibleConfiguredEnabledFiles(string? contentType, string? key,
        bool enabled, bool shouldRead)
    {
        var file = new OfflineSource();
        var plugin = new OpenSubtitlesMetadataPlugin(() => key,
            (_, _, _) => throw new InvalidOperationException("An unreadable source must not reach the network."));
        var manager = new OnlineMetadataExtensionManager(enabled ? [new("test", "1", plugin)] : []);
        var request = new OnlineMetadataRequest(null, null, "en")
        {
            File = new OnlineMetadataFile(contentType, file)
        };

        var result = await manager.FetchAsync(["opensubtitles"], request, TimeSpan.FromSeconds(5),
            CancellationToken.None);

        Assert.Equal(shouldRead ? 1 : 0, file.Reads);
        Assert.Empty(result.Facts);
        if (enabled)
            Assert.False(Assert.Single(result.Results).Succeeded);
        else
            Assert.Empty(result.Results);
    }

    private sealed class OfflineSource : IMediaSource
    {
        public int Reads { get; private set; }
        public long Length => 128 * 1024;

        public ValueTask<ReadOnlyMemory<byte>> ReadAsync(long offset, int count, CancellationToken cancellationToken)
        {
            Reads++;
            throw new FileNotFoundException();
        }
    }
}

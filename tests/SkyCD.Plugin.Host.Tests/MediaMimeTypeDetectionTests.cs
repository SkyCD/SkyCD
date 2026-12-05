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

public sealed class MediaMimeTypeDetectionTests
{
    private static readonly MediaItem GenericItem = new(".bin", "application/octet-stream", 0);

    [Fact]
    public async Task DetectorRefinesTheTypeEveryLaterCollectorReceives()
    {
        var calls = new List<string>();
        var seen = new List<string?>();
        var manager = new MediaExtensionManager([
            new MediaProvider("detector", "1", new Detector("image/png", calls)),
            new MediaProvider("collector", "1", new Collector(seen))]);

        await ProcessAsync(manager, GenericItem);

        Assert.Equal(["detector"], calls);
        Assert.Equal(["image/png"], seen);
    }

    [Fact]
    public async Task SpecificTypeIsNeverSecondGuessedAndTheDetectorDoesNotRun()
    {
        var calls = new List<string>();
        var seen = new List<string?>();
        var manager = new MediaExtensionManager([
            new MediaProvider("detector", "1", new Detector("image/png", calls)),
            new MediaProvider("collector", "1", new Collector(seen))]);
        var item = new MediaItem(".pdf", "application/pdf", 0);

        await ProcessAsync(manager, item);

        Assert.Empty(calls);
        Assert.Equal(["application/pdf"], seen);
        Assert.DoesNotContain(manager.ResolveProviders(item), provider => provider.PluginId == "detector");
        Assert.Contains(manager.ResolveProviders(GenericItem), provider => provider.PluginId == "detector");
    }

    [Fact]
    public async Task DetectorsThatDisagreeKeepTheOriginalType()
    {
        var seen = new List<string?>();
        var manager = new MediaExtensionManager([
            new MediaProvider("first", "1", new Detector("image/png", [])),
            new MediaProvider("second", "1", new Detector("image/jpeg", [])),
            new MediaProvider("collector", "1", new Collector(seen))]);

        await ProcessAsync(manager, GenericItem);

        Assert.Equal(["application/octet-stream"], seen);
    }

    [Fact]
    public async Task DetectorFailureIsBestEffortAndDoesNotFailThePass()
    {
        var seen = new List<string?>();
        var manager = new MediaExtensionManager([
            new MediaProvider("broken", "1", new ThrowingDetector()),
            new MediaProvider("collector", "1", new Collector(seen))]);

        var results = await ProcessAsync(manager, GenericItem);

        Assert.Equal(["application/octet-stream"], seen);
        var result = Assert.Single(results);
        Assert.Equal("collector", result.PluginId);
        Assert.False(result.Failed);
    }

    [Fact]
    public async Task RefinedTypeAddsProvidersThatOnlyMatchTheDetectedType()
    {
        var seen = new List<string?>();
        var manager = new MediaExtensionManager([
            new MediaProvider("detector", "1", new Detector("image/png", [])),
            new MediaProvider("png-only", "1", new Collector(seen, ["image/png"], extensions: []))]);
        var item = new MediaItem(".bin", "application/octet-stream", 0);

        Assert.DoesNotContain(manager.ResolveProviders(item, MediaProviderSelection.Standard),
            provider => provider.PluginId == "png-only");
        await ProcessAsync(manager, item);

        Assert.Equal(["image/png"], seen);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("application/octet-stream", true)]
    [InlineData("application/x-compressed", true)]
    [InlineData("binary/octet-stream; charset=binary", true)]
    [InlineData("image/png", false)]
    [InlineData("application/pdf", false)]
    public void GenericPolicyClassifiesContentNeutralTypes(string? mimeType, bool generic)
    {
        Assert.Equal(generic, MediaMimeType.IsGeneric(mimeType));
    }

    [Fact]
    public void RefinementRequiresAGenericCurrentTypeAndOneSpecificDetection()
    {
        Assert.Equal("image/png", MediaMimeType.SelectRefined("application/octet-stream", ["image/png", "image/png"]));
        Assert.Null(MediaMimeType.SelectRefined("application/octet-stream", ["image/png", "image/jpeg"]));
        Assert.Null(MediaMimeType.SelectRefined("application/octet-stream", ["application/x-compressed"]));
        Assert.Null(MediaMimeType.SelectRefined("application/pdf", ["image/png"]));
        Assert.Null(MediaMimeType.SelectRefined(null, []));
    }

    private static Task<IReadOnlyList<MediaProviderResult>> ProcessAsync(MediaExtensionManager manager,
        MediaItem item) =>
        manager.ProcessAsync(item, _ => Task.FromResult<Stream>(new MemoryStream()));

    private static MediaMetadataSchema DetectorSchema() =>
        new("test.mime", 1, [new MediaMetadataField("MimeType", MediaMetadataType.Text)]);

    private sealed class Detector(string mimeType, List<string> calls) : IMediaMetadataCapability
    {
        public MediaDescriptor Descriptor { get; } =
            new(["*"], ["*"], DetectorSchema(), Priority: 1000);

        public Task<MediaExtractionResult> ExtractAsync(MediaItem item, IMediaSource source,
            IProgress<MediaProgress>? progress, CancellationToken cancellationToken)
        {
            calls.Add("detector");
            return Task.FromResult(new MediaExtractionResult(
                [new MediaMetadataValue("MimeType", MediaMetadataType.Text, mimeType)]));
        }
    }

    private sealed class ThrowingDetector : IMediaMetadataCapability
    {
        public MediaDescriptor Descriptor { get; } =
            new(["*"], ["*"], DetectorSchema(), Priority: 1000);

        public Task<MediaExtractionResult> ExtractAsync(MediaItem item, IMediaSource source,
            IProgress<MediaProgress>? progress, CancellationToken cancellationToken) =>
            throw new InvalidDataException("malformed header");
    }

    private sealed class Collector(List<string?> seen, string[]? contentTypes = null,
        string[]? extensions = null) : IMediaMetadataCapability
    {
        public MediaDescriptor Descriptor { get; } = new(
            extensions ?? ["*"], contentTypes ?? ["*"],
            new MediaMetadataSchema("test.collector", 1, [new MediaMetadataField("value", MediaMetadataType.Text)]),
            Priority: 10);

        public Task<MediaExtractionResult> ExtractAsync(MediaItem item, IMediaSource source,
            IProgress<MediaProgress>? progress, CancellationToken cancellationToken)
        {
            seen.Add(item.ContentType);
            return Task.FromResult(new MediaExtractionResult([]));
        }
    }
}

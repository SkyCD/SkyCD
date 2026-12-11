using KnownPropertyKeys = SkyCD.SDK.Capabilities.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Properties;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public sealed class MediaMimeTypeDetectionTests
{
    private static MediaScanItem GenericItem => new(".bin", "application/octet-stream", 0);

    [Fact]
    public async Task DetectorRefinesTheTypeEveryLaterCollectorReceives()
    {
        var calls = new List<string>();
        var seen = new List<string?>();
        var item = GenericItem;
        item.Properties[KnownPropertyKeys.MimeType] = item.ContentType;
        var collector = new Collector(seen, onGathering: () =>
            Assert.Equal("application/octet-stream", item.Properties[KnownPropertyKeys.MimeType]));
        var manager = new MediaExtensionManager([
            new MediaProvider("detector", "1", new Detector("image/png", calls)),
            new MediaProvider("collector", "1", collector)]);

        await ProcessAsync(manager, item);

        Assert.Equal("image/png", item.Properties[KnownPropertyKeys.MimeType]);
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
        var item = new MediaScanItem(".pdf", "application/pdf", 0);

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
    public async Task DetectorMimeTypeSurvivesALaterException()
    {
        var seen = new List<string?>();
        var manager = new MediaExtensionManager([
            new MediaProvider("broken", "1", new ThrowingDetector("image/png")),
            new MediaProvider("png-only", "1", new Collector(seen, ["image/png"], extensions: []))]);

        var results = await ProcessAsync(manager, GenericItem);

        Assert.Equal(["image/png"], seen);
        var failure = Assert.Single(results, result => result.Failed);
        Assert.Equal("image/png", failure.Properties![KnownPropertyKeys.MimeType]);
    }

    [Fact]
    public async Task TimedOutDetectorDoesNotRefineMimeType()
    {
        var seen = new List<string?>();
        var item = GenericItem;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = new MediaExtensionManager([
            new MediaProvider("slow", "1", new SlowDetector(started)),
            new MediaProvider("collector", "1", new Collector(seen))]);

        await manager.ProcessAsync(item, _ => Task.FromResult<Stream>(new MemoryStream()),
            limits: new MediaExecutionLimits(TimeoutMilliseconds: 500));

        Assert.True(started.Task.IsCompletedSuccessfully);
        Assert.Equal(["application/octet-stream"], seen);
        Assert.False(item.Properties.ContainsKey(KnownPropertyKeys.MimeType));
    }

    [Fact]
    public async Task RefinedTypeAddsProvidersThatOnlyMatchTheDetectedType()
    {
        var seen = new List<string?>();
        var manager = new MediaExtensionManager([
            new MediaProvider("detector", "1", new Detector("image/png", [])),
            new MediaProvider("png-only", "1", new Collector(seen, ["image/png"], extensions: []))]);
        var item = new MediaScanItem(".bin", "application/octet-stream", 0);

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
        MediaScanItem item) =>
        manager.ProcessAsync(item, _ => Task.FromResult<Stream>(new MemoryStream()));

    private static FileMetadataOutput DetectorSchema() =>
        new("test.mime", 1, [KnownPropertyKeys.MimeType]);

    private abstract class Gatherer(string id, FileMetadataOutput descriptor) : IMetadataGatherer
    {
        public string SourceId => id;
        public string DisplayName => id;
        public MetadataGatheringScope Scopes => MetadataGatheringScope.File;
        public IReadOnlyList<string> SupportedExtensions => descriptor.Extensions;
        public IReadOnlyList<string> SupportedContentTypes => descriptor.ContentTypes;
        public int GatheringPriority => descriptor.Priority;
        public bool IsOptIn => descriptor.IsOptIn;
        public string OutputSchemaId => descriptor.SchemaId;
        public int OutputSchemaVersion => descriptor.SchemaVersion;
        public IReadOnlyList<string> OutputPropertyKeys => descriptor.PropertyKeys;
        public IReadOnlyDictionary<string, string>? OutputUnits => descriptor.Units;

        public bool IsSupported(MetadataTarget target, MetadataGatheringInput input, IDictionary<string, object> properties) =>
            input.FileName is not null;

        public abstract Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken);
    }

    private sealed class Detector(string mimeType, List<string> calls)
        : Gatherer("detector", DetectorSchema() with { Extensions = ["*"], ContentTypes = ["*"], Priority = 1000 })
    {
        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            calls.Add("detector");
            properties[KnownPropertyKeys.MimeType] = mimeType;
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }

    private sealed class ThrowingDetector(string? mimeType = null)
        : Gatherer("broken", DetectorSchema() with { Extensions = ["*"], ContentTypes = ["*"], Priority = 1000 })
    {
        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            if (mimeType is not null) properties[KnownPropertyKeys.MimeType] = mimeType;
            throw new InvalidDataException("malformed header");
        }
    }

    private sealed class SlowDetector(TaskCompletionSource started)
        : Gatherer("slow", DetectorSchema() with { Extensions = ["*"], ContentTypes = ["*"], Priority = 1000 })
    {
        public override async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, CancellationToken cancellationToken)
        {
            properties[KnownPropertyKeys.MimeType] = "image/png";
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return MetadataGatheringResult.Success(SourceId);
        }
    }

    private sealed class Collector(List<string?> seen, string[]? contentTypes = null, string[]? extensions = null,
        Action? onGathering = null)
        : Gatherer("collector", new FileMetadataOutput("test.collector", 1, ["value"])
        { Extensions = extensions ?? ["*"], ContentTypes = contentTypes ?? ["*"], Priority = 10 })
    {
        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            Assert.IsAssignableFrom<IPropertiesCollection>(properties);
            onGathering?.Invoke();
            seen.Add(properties.TryGetValue(KnownPropertyKeys.MimeType, out var type) ? type as string : null);
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }
}

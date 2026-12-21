using SkyCD.TestSupport;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.SDK.Database.Catalog.Properties;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public sealed class MediaMimeTypeDetectionTests
{
    [Fact]
    public async Task DetectorRefinesTheTypeEveryLaterCollectorReceives()
    {
        var calls = new List<string>();
        var seen = new List<string?>();
        var properties = new PropertiesCollection { [KnownPropertyKeys.MimeType] = "application/octet-stream" };
        var collector = new Collector(seen, onGathering: () =>
            Assert.Equal("application/octet-stream", properties[KnownPropertyKeys.MimeType]));
        var manager = new MediaExtensionManager([
            new MediaProvider("detector", "1", new Detector("image/png", calls)),
            new MediaProvider("collector", "1", collector)]);

        await ProcessAsync(manager, Input(mimeType: "application/octet-stream"), properties);

        Assert.Equal("image/png", properties[KnownPropertyKeys.MimeType]);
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
        var specific = new PropertiesCollection { [KnownPropertyKeys.MimeType] = "application/pdf" };

        await ProcessAsync(manager, Input("source.pdf", "application/pdf"), specific);

        Assert.Empty(calls);
        Assert.Equal(["application/pdf"], seen);
        Assert.Equal("application/pdf", specific[KnownPropertyKeys.MimeType]);
        var generic = new PropertiesCollection();
        var results = await ProcessAsync(manager, Input(mimeType: "application/octet-stream"), generic);
        Assert.Contains(results, result => result.PluginId == "detector");
    }

    [Fact]
    public async Task LaterDetectorSkipsWhenEarlierDetectorHasSetASpecificType()
    {
        var seen = new List<string?>();
        var manager = new MediaExtensionManager([
            new MediaProvider("first", "1", new Detector("image/png", [])),
            new MediaProvider("second", "1", new Detector("image/jpeg", [], priority: 900)),
            new MediaProvider("collector", "1", new Collector(seen))]);

        await ProcessAsync(manager, Input(mimeType: "application/octet-stream"));

        Assert.Equal(["image/png"], seen);
    }

    [Fact]
    public async Task DetectorFailureIsBestEffortAndDoesNotFailThePass()
    {
        var seen = new List<string?>();
        var manager = new MediaExtensionManager([
            new MediaProvider("broken", "1", new ThrowingDetector()),
            new MediaProvider("collector", "1", new Collector(seen))]);

        var results = await ProcessAsync(manager, Input(mimeType: "application/octet-stream"));

        Assert.Equal(["application/octet-stream"], seen);
        Assert.Contains(results, result => result.PluginId == "broken" && result.Failed);
        Assert.Contains(results, result => result.PluginId == "collector" && !result.Failed);
    }

    [Fact]
    public async Task DetectorMimeTypeSurvivesALaterException()
    {
        var seen = new List<string?>();
        var manager = new MediaExtensionManager([
            new MediaProvider("broken", "1", new ThrowingDetector("image/png")),
            new MediaProvider("png-only", "1", new Collector(seen, ["image/png"], extensions: []))]);

        var results = await ProcessAsync(manager, Input(mimeType: "application/octet-stream"));

        Assert.Equal(["image/png"], seen);
        var failure = Assert.Single(results, result => result.Failed);
        Assert.Equal("image/png", failure.Properties![KnownPropertyKeys.MimeType]);
    }

    [Fact]
    public async Task TimedOutDetectorDoesNotRefineMimeType()
    {
        var seen = new List<string?>();
        var properties = new PropertiesCollection();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = new MediaExtensionManager([
            new MediaProvider("slow", "1", new SlowDetector(started)),
            new MediaProvider("collector", "1", new Collector(seen))]);

        await ProcessAsync(manager, Input(mimeType: "application/octet-stream"), properties,
            limits: new MediaExecutionLimits(TimeoutMilliseconds: 500));

        Assert.True(started.Task.IsCompletedSuccessfully);
        Assert.Equal(["application/octet-stream"], seen);
        Assert.False(properties.ContainsKey(KnownPropertyKeys.MimeType));
    }

    [Fact]
    public async Task RefinedTypeAddsProvidersThatOnlyMatchTheDetectedType()
    {
        var seen = new List<string?>();
        var manager = new MediaExtensionManager([
            new MediaProvider("detector", "1", new Detector("image/png", [])),
            new MediaProvider("png-only", "1", new Collector(seen, ["image/png"], extensions: []))]);

        await ProcessAsync(manager, Input(mimeType: "application/octet-stream"));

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

    private static MetadataGatheringInput Input(string fileName = "source.bin", string? mimeType = null) =>
        new() { FileName = fileName, MimeType = mimeType };

    private static Task<IReadOnlyList<MediaProviderResult>> ProcessAsync(MediaExtensionManager manager,
        MetadataGatheringInput input, IDictionary<string, object?>? properties = null,
        MediaExecutionLimits? limits = null) =>
        manager.ProcessAsync(input,
            _ => Task.FromResult<Stream>(new MemoryStream()), properties, limits: limits);

    private static TestFileGathererOptions DetectorSchema() =>
        new("test.mime", 1);

    private abstract class Gatherer(string id, TestFileGathererOptions descriptor) : IMetadataGathererCapability
    {
        public string SourceId => id;
        public string DisplayName => id;
        public IReadOnlyList<string> SupportedExtensions => descriptor.Extensions;
        public IReadOnlyList<string> SupportedContentTypes => descriptor.ContentTypes;
        public int GatheringPriority => descriptor.Priority;
        public bool IsOptIn => descriptor.IsOptIn;

        public bool IsSupported(MetadataGatheringInput input) =>
            descriptor.SchemaId == "test.mime"
                ? input.FileName is not null && MediaMimeType.IsGeneric(input.MimeType)
                : input.MatchesFile(SupportedExtensions, SupportedContentTypes);

        public abstract Task<MetadataGatheringResult> GatherAsync(MetadataGatheringInput input, IDictionary<string, object> properties,
            CancellationToken cancellationToken);
    }

    private sealed class Detector(string mimeType, List<string> calls, int priority = 1000)
        : Gatherer("detector", DetectorSchema() with { Priority = priority })
    {
        public override Task<MetadataGatheringResult> GatherAsync(MetadataGatheringInput input, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            calls.Add("detector");
            properties[KnownPropertyKeys.MimeType] = mimeType;
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }

    private sealed class ThrowingDetector(string? mimeType = null)
        : Gatherer("broken", DetectorSchema() with { Priority = 1000 })
    {
        public override Task<MetadataGatheringResult> GatherAsync(MetadataGatheringInput input, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            if (mimeType is not null) properties[KnownPropertyKeys.MimeType] = mimeType;
            throw new InvalidDataException("malformed header");
        }
    }

    private sealed class SlowDetector(TaskCompletionSource started)
        : Gatherer("slow", DetectorSchema() with { Priority = 1000 })
    {
        public override async Task<MetadataGatheringResult> GatherAsync(MetadataGatheringInput input, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            properties[KnownPropertyKeys.MimeType] = "image/png";
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return MetadataGatheringResult.Success(SourceId);
        }
    }

    private sealed class Collector(List<string?> seen, string[]? contentTypes = null, string[]? extensions = null,
        Action? onGathering = null)
        : Gatherer("collector", new TestFileGathererOptions("test.collector", 1)
        { Extensions = extensions ?? ["*"], ContentTypes = contentTypes ?? ["*"], Priority = 10 })
    {
        public override Task<MetadataGatheringResult> GatherAsync(MetadataGatheringInput input, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            Assert.IsAssignableFrom<IPropertiesCollection>(properties);
            onGathering?.Invoke();
            seen.Add(properties.TryGetValue(KnownPropertyKeys.MimeType, out var type) ? type as string : null);
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }
}

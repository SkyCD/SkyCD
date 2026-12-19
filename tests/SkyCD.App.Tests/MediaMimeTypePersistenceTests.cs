using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Capabilities.Media;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class MediaMimeTypePersistenceTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("application/octet-stream")]
    public async Task ExtensionStageFillsAnAbsentOrGenericContentType(string? stored)
    {
        var properties = Properties(stored);
        await ProcessAsync(new MediaExtensionManager([]), "photo.png", stored, properties);

        Assert.Equal("image/png", properties[KnownPropertyKeys.MimeType]);
    }

    [Fact]
    public async Task StoredSpecificContentTypeIsKeptWhenTheExtensionDiffers()
    {
        var properties = Properties("application/pdf");
        await ProcessAsync(new MediaExtensionManager([]), "photo.png", "application/pdf", properties);

        Assert.Equal("application/pdf", properties[KnownPropertyKeys.MimeType]);
    }

    [Fact]
    public async Task DetectionRefinesAGenericContentTypeInTheSharedQueue()
    {
        var detector = new Detector("image/png");
        var properties = Properties("application/octet-stream");
        await ProcessAsync(new MediaExtensionManager([new MediaProvider("detector", "1", detector)]),
            "IMG_0001.bin", "application/octet-stream", properties);

        Assert.Equal("image/png", properties[KnownPropertyKeys.MimeType]);
        Assert.Equal(1, detector.Calls);
    }

    [Fact]
    public async Task DetectionIsNotInvokedForASpecificContentType()
    {
        var detector = new Detector("image/png");
        var properties = Properties("application/pdf");
        await ProcessAsync(new MediaExtensionManager([new MediaProvider("detector", "1", detector)]),
            "document", "application/pdf", properties);

        Assert.Equal("application/pdf", properties[KnownPropertyKeys.MimeType]);
        Assert.Equal(0, detector.Calls);
    }

    [Fact]
    public async Task ConfigFileDetectionRunsBeforeTheExtensionTable()
    {
        var properties = Properties(null);
        var manager = new MediaExtensionManager([]);
        manager.SetExtensionMimeTypeResolver(extension => extension == ".config" ? "text/plain" : null);

        await ProcessAsync(manager, "config", null, properties, ".git/config");

        Assert.Equal("text/x-git-config", properties[KnownPropertyKeys.MimeType]);
    }

    private static Dictionary<string, object?> Properties(string? mimeType) => mimeType is null
        ? []
        : new Dictionary<string, object?> { [KnownPropertyKeys.MimeType] = mimeType };

    private static Task ProcessAsync(MediaExtensionManager manager, string fileName, string? mimeType,
        IDictionary<string, object?> properties, string? path = null)
    {
        using var input = new MetadataGatheringInput { FileName = fileName, Path = path, MimeType = mimeType };
        return manager.ProcessAsync(MetadataTarget.Text(fileName), input,
            _ => Task.FromResult(System.IO.Stream.Null), properties, length: 12);
    }

    private sealed class Detector(string mimeType) : IMetadataGatherer
    {
        public string SourceId => "test.detector";
        public string DisplayName => "Detector";
        public int GatheringPriority => 1000;
        public int Calls { get; private set; }

        public bool IsSupported(MetadataGatheringInput input) =>
            input.FileName is not null && MediaMimeType.IsGeneric(input.MimeType);

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, CancellationToken cancellationToken) =>
            Task.FromResult(MetadataGatheringResult.Success(SourceId));

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            Calls++;
            properties[KnownPropertyKeys.MimeType] = mimeType;
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }
}

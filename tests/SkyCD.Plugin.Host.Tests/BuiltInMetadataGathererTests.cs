using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public sealed class BuiltInMetadataGathererTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("application/octet-stream")]
    public async Task ExtensionBuiltInResolvesAbsentOrGenericTypes(string? stored)
    {
        var properties = new Dictionary<string, object?>();
        using var input = new MetadataGatheringInput { FileName = "photo.png", MimeType = stored };
        var manager = new MediaExtensionManager([]);

        await manager.ProcessBuiltInsAsync(input, properties);

        Assert.Equal("image/png", properties[KnownPropertyKeys.MimeType]);
    }

    [Fact]
    public async Task ExtensionBuiltInLeavesASpecificTypeUntouched()
    {
        var properties = new Dictionary<string, object?> { [KnownPropertyKeys.MimeType] = "application/pdf" };
        using var input = new MetadataGatheringInput { FileName = "photo.png", MimeType = "application/pdf" };
        var manager = new MediaExtensionManager([]);

        await manager.ProcessBuiltInsAsync(input, properties);

        Assert.Equal("application/pdf", properties[KnownPropertyKeys.MimeType]);
    }

    [Fact]
    public async Task ConfigBuiltInHasHigherPriorityThanExtensionMapping()
    {
        var properties = new Dictionary<string, object?>();
        using var input = new MetadataGatheringInput { FileName = "config", Path = ".git/config" };
        var manager = new MediaExtensionManager([]);
        manager.SetExtensionMimeTypeResolver(extension => extension == ".config" ? "text/plain" : null);

        await manager.ProcessBuiltInsAsync(input, properties);

        Assert.Equal("text/x-git-config", properties[KnownPropertyKeys.MimeType]);
    }

    [Fact]
    public async Task BuiltInsResolveTheTypeBeforePluginProvidersRun()
    {
        var provider = new RecordingGatherer();
        var manager = new MediaExtensionManager([new MediaProvider("plugin", "1", provider)]);
        var properties = new Dictionary<string, object?>();
        using var input = new MetadataGatheringInput
        {
            FileName = "photo.png",
            MimeType = "application/octet-stream"
        };

        var results = await manager.ProcessAsync(input,
            _ => Task.FromResult(System.IO.Stream.Null), properties);

        Assert.Equal("image/png", properties[KnownPropertyKeys.MimeType]);
        Assert.Equal("image/png", provider.InputMimeType);
        Assert.Equal("image/png", provider.PropertyMimeType);
        Assert.Single(results);
    }

    private sealed class RecordingGatherer : IMetadataGathererCapability
    {
        public string SourceId => "recording";
        public string DisplayName => "Recording";
        public int GatheringPriority => 1000;
        public string? InputMimeType { get; private set; }
        public object? PropertyMimeType { get; private set; }

        public bool IsSupported(MetadataGatheringInput input) => input.FileName is not null;

        public Task<MetadataGatheringResult> GatherAsync(MetadataGatheringInput input, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            InputMimeType = input.MimeType;
            properties.TryGetValue(KnownPropertyKeys.MimeType, out var mimeType);
            PropertyMimeType = mimeType;
            properties["Recorded"] = true;
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }
}

using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Host.Media;
using SkyCD.Presentation.MediaCache;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Models;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class RemoteMetadataSourceTests
{
    [Fact]
    public async Task CollectAsync_UsesTemporaryDownloadPathWithoutChangingCatalogSource()
    {
        var provider = new CapturingGatherer();
        var service = new MediaMetadataService(new MediaExtensionManager([
            new MediaProvider("test.capture", "1", provider)
        ]), fileSources: [new MemoryFileSource(new byte[12])]);
        var entry = new CatalogDocument
        {
            Id = "manual",
            Name = "manual.pdf",
            Type = CatalogDocumentType.File,
            Size = 1024,
            Properties = new PropertiesCollection { ["URL"] = "https://downloads.example.com/manual.pdf" }
        };

        var outcome = await service.CollectAsync(entry, [entry]);

        Assert.True(outcome.Stored);
        Assert.Equal(MetadataTargetKind.FilePath, provider.Target!.Kind);
        Assert.NotNull(provider.Path);
        Assert.EndsWith("manual.pdf", provider.Path);
        Assert.Equal("manual.pdf", provider.FileName);
        Assert.Equal(12L, provider.Length);
        Assert.Equal("Captured", entry.Properties["Title"]);
        Assert.Equal("application/pdf", entry.Properties[KnownPropertyKeys.MimeType]);
        Assert.DoesNotContain(KnownPropertyKeys.FullName, entry.Properties.Keys);
    }

    private sealed class CapturingGatherer : FixtureFileGatherer
    {
        public MetadataTarget? Target { get; private set; }
        public string? Path { get; private set; }
        public string? FileName { get; private set; }
        public long Length { get; private set; }
        public override TestFileGathererOptions FileOutput => new("test.capture", 1) { Extensions = [".pdf"] };

        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            Target = target;
            Path = input.Path;
            FileName = input.FileName;
            Length = (long)properties["Length"]!;
            return Task.FromResult(Publish(properties, ("Title", "Captured")));
        }
    }

    private sealed class MemoryFileSource(byte[] bytes) : ICatalogFileSource
    {
        public Task<Stream> OpenCatalogItemAsStreamAsync(CatalogItem file, CancellationToken cancellationToken)
        {
            Assert.Equal("application/pdf", file.Properties[KnownPropertyKeys.MimeType]);
            return Task.FromResult<Stream>(new MemoryStream(bytes));
        }
    }
}

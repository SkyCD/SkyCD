using System.IO;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Presentation.MediaCache;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class RemoteMetadataSourceTests
{
    [Fact]
    public void MetadataRequestUsesTemporaryFileWithoutChangingCatalogSource()
    {
        var entry = new CatalogDocument
        {
            Id = "manual",
            Name = "manual.pdf",
            Properties = { ["URL"] = "https://downloads.example.com/manual.pdf" }
        };
        var temporaryPath = Path.Combine("temporary-download", entry.Name);
        var request = MediaExtractionRequest.ForCatalogEntry(entry, _ => Task.FromResult<Stream>(new MemoryStream()),
            temporarySourcePath: temporaryPath, sourceSize: 1024);

        Assert.Equal(temporaryPath, request.SourcePath);
        Assert.Equal(MediaSourceFingerprint.ForCatalogEntry(entry), request.Fingerprint);
        Assert.DoesNotContain("FullName", entry.Properties.Keys);
    }
}

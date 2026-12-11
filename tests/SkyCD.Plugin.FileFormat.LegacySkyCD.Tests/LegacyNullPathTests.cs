using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Plugin.FileFormat.CompressedTextSkyCD;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using Xunit;

namespace SkyCD.LegacyFormats.Tests;

public sealed class LegacyNullPathTests
{
    [Theory]
    [InlineData("legacy-scd")]
    [InlineData("legacy-scd-binary")]
    public async Task ScdRejectsANulInALaterEntryBeforeWritingAnyBytes(string formatId)
    {
        IFileWriter plugin = formatId == "legacy-scd" ? new LegacyScdPlugin() : new LegacyScdBinaryPlugin();
        using var files = new LegacyScdTestFiles();
        CatalogRecord[] records =
        [
            new("valid", "valid.txt", CatalogRecordKind.File) { Size = 4 },
            new("invalid", "bad\0name.txt", CatalogRecordKind.File) { Size = 4 }
        ];

        var exception = await Assert.ThrowsAnyAsync<IOException>(() => plugin.WriteAsync(files.Output, records.ToAsyncEnumerable()));

        Assert.Contains("NUL character", exception.Message);
        if (File.Exists(files.Output))
        {
            Assert.Equal(0, new FileInfo(files.Output).Length);
        }
    }

    [Fact]
    public async Task CscdCanReopenAnEntryWithAnEmbeddedNul()
    {
        const string name = "bad\0name.txt";
        var plugin = new LegacyCscdPlugin();
        using var files = new LegacyScdTestFiles();
        CatalogRecord[] records = [new("entry", name, CatalogRecordKind.File) { Size = 4 }];

        var bytes = await plugin.WriteAsync(files.Output, records.ToAsyncEnumerable());

        Assert.Equal(new FileInfo(files.Output).Length, bytes);
        var items = await plugin.ReadAsync(files.Output).Records.ToArrayAsync();
        Assert.Equal(name, Assert.Single(items).Path);
    }
}

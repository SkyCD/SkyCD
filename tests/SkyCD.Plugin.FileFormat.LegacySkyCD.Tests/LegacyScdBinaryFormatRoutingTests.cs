using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.Runtime.Managers;
using Xunit;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.LegacyFormats.Tests;

public sealed class LegacyScdBinaryFormatRoutingTests
{
    [Fact]
    public void RewritableFormats_RequiresTheSharedReaderAndKeepsTextScdAsTheDefault()
    {
        var binary = new LegacyScdBinaryPlugin();
        var manager = new FileFormatManager([binary, new LegacyScdPlugin()]);

        Assert.Empty(new FileFormatManager([binary]).GetRewritableFormats());
        Assert.Equal(["legacy-scd", "legacy-scd-binary"],
            manager.GetRewritableFormats().Select(format => format.FormatId));
        Assert.Equal("legacy-scd", manager.ResolveFormatId(null, "catalog.scd", forWrite: true));
    }

    [Fact]
    public async Task SaveFormats_ExposeTextAndBinaryScdChoices_AndRouteTheSelectedBinaryFormat()
    {
        var manager = new FileFormatManager([new LegacyScdPlugin(), new LegacyScdBinaryPlugin()]);
        var formats = manager.GetSaveFormats();
        Assert.Equal(["legacy-scd-binary", "legacy-scd"], formats.Select(format => format.FormatId).ToArray());

        var directory = Directory.CreateTempSubdirectory("skycd-binary-test-");
        try
        {
            var path = Path.Combine(directory.FullName, "catalog.scd");
            var entry = new CatalogRecord("", "File.txt", CatalogRecordKind.File) { Path = @"[Disk]\File.txt", Size = 1 };
            await manager.WriteCatalogFileAsync("legacy-scd-binary", path, new[] { entry }.ToAsyncEnumerable());
            Assert.Equal("# SkyCD File", System.Text.Encoding.ASCII.GetString(await File.ReadAllBytesAsync(path), 0, 12));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}

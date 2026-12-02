using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.Runtime.Managers;
using Xunit;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Models;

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

        var catalog = new LegacyScdCatalog();
        catalog.Entries.Add(new LegacyScdEntry { Path = @"[Disk]\File.txt", SizeBytes = 1 });
        await using var target = new MemoryStream();
        var result = await manager.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "legacy-scd-binary",
            FileName = "catalog.scd",
            Target = target,
            Payload = catalog
        });

        Assert.True(result.Success, result.Error);
        Assert.Equal("# SkyCD File", System.Text.Encoding.ASCII.GetString(target.ToArray(), 0, 12));
    }
}

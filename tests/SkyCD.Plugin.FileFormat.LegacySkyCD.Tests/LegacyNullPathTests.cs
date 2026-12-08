using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SkyCD.Plugin.FileFormat.CompressedTextSkyCD;
using SkyCD.Plugin.FileFormat.CompressedTextSkyCD.Models;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Models;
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
        IFileFormatPluginCapability plugin = formatId == "legacy-scd" ? new LegacyScdPlugin() : new LegacyScdBinaryPlugin();
        using var output = new MemoryStream();
        Dictionary<string, object?>[] rows =
        [
            new() { ["id"] = "valid", ["name"] = "valid.txt", ["kind"] = "file", ["size"] = 4L },
            new() { ["id"] = "invalid", ["name"] = "bad\0name.txt", ["kind"] = "file", ["size"] = 4L }
        ];

        var result = await plugin.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = formatId,
            Target = output,
            Payload = rows
        });

        Assert.False(result.Success);
        Assert.Contains("NUL character", result.Error);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public async Task CscdCanReopenAnEntryWithAnEmbeddedNul()
    {
        const string name = "bad\0name.txt";
        var plugin = new LegacyCscdPlugin();
        using var output = new MemoryStream();
        var result = await plugin.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "legacy-cscd",
            Target = output,
            Payload = new Dictionary<string, object?>[]
            {
                new() { ["id"] = "entry", ["name"] = name, ["kind"] = "file", ["size"] = 4L }
            }
        });

        Assert.True(result.Success, result.Error);
        output.Position = 0;
        var read = await plugin.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "legacy-cscd",
            Source = output
        });

        Assert.True(read.Success, read.Error);
        Assert.Equal(name, Assert.Single(Assert.IsType<LegacyCscdCatalog>(read.Payload).Entries).Path);
    }
}

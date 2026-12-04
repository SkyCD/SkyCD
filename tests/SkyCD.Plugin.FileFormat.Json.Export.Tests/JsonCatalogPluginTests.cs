using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.FileFormat.Json.Export;
using SkyCD.Plugin.Runtime.Managers;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class JsonCatalogPluginTests
{
    [Fact]
    public void GetExportFormats_ExposesJsonPluginMetadata()
    {
        var service = CreateService();

        var openFormats = service.GetOpenFormats();
        var saveFormats = service.GetExportFormats();

        Assert.DoesNotContain(openFormats, format => format.FormatId == "skycd-json");
        Assert.Contains(saveFormats, format => format.FormatId == "skycd-json" && format.Extensions.Contains(".json"));
    }

    [Fact]
    public async Task ReadAsync_RejectsInput()
    {
        var result = await new JsonCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-json",
            Source = Stream.Null
        });

        Assert.False(result.Success);
        Assert.Null(result.Payload);
    }

    [Fact]
    public async Task WriteAsync_PreservesTheSchemaAndPayload()
    {
        await using var target = new MemoryStream();
        var rows = new[] { new { Id = "123", Name = "Music �.mp3" } };
        var write = await CreateService().WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-json",
            Target = target,
            Payload = rows
        });
        Assert.True(write.Success, write.Error);

        target.Position = 0;
        using var document = await JsonDocument.ParseAsync(target);
        var root = document.RootElement;
        Assert.Equal("skycd.catalog.v1", root.GetProperty("schemaVersion").GetString());
        var row = Assert.Single(root.GetProperty("payload").EnumerateArray());
        Assert.Equal("123", row.GetProperty("id").GetString());
        Assert.Equal("Music �.mp3", row.GetProperty("name").GetString());
    }

    private static FileFormatManager CreateService() => new([new JsonCatalogPlugin()]);
}

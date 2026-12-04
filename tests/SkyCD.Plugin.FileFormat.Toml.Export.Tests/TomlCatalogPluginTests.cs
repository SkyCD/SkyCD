using Tomlyn;
using Tomlyn.Model;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.FileFormat.Toml.Export;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class TomlCatalogPluginTests
{
    [Fact]
    public void GetExportFormats_ExposesTomlMetadata()
    {
        var service = CreateService();

        var openFormats = service.GetOpenFormats();
        var exportFormats = service.GetExportFormats();

        Assert.DoesNotContain(openFormats, format => format.FormatId == "skycd-toml" && format.Extensions.Contains(".toml"));
        Assert.Contains(exportFormats, format => format.FormatId == "skycd-toml" && format.Extensions.Contains(".toml"));
    }

    [Theory]
    [InlineData(false, "alpha", "beta")]
    [InlineData(true, "beta", "alpha")]
    public async Task WriteAsync_OrdersRowsByNodeIdUnlessInputOrderIsPreserved(
        bool preserveInputOrder, string firstNodeId, string secondNodeId)
    {
        var rows = new List<Dictionary<string, object?>>
        {
            new() { ["nodeId"] = "beta", ["kind"] = "file", ["name"] = "B.txt" },
            new() { ["nodeId"] = "alpha", ["kind"] = "file", ["name"] = "A.txt" }
        };
        var plugin = new TomlCatalogPlugin();
        await using var target = new MemoryStream();

        var write = await plugin.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-toml",
            Target = target,
            Payload = rows,
            PreserveInputOrder = preserveInputOrder
        });
        Assert.True(write.Success, write.Error);

        target.Position = 0;
        var written = ParseRows(target);
        Assert.Equal(new[] { firstNodeId, secondNodeId }, written.Select(row => row["nodeId"]).ToArray());
    }

    private static List<Dictionary<string, string?>> ParseRows(Stream output)
    {
        using var reader = new StreamReader(output);
        var model = TomlSerializer.Deserialize<TomlTable>(reader.ReadToEnd())!;
        return ((TomlTableArray)model["nodes"]).Select(row =>
            row.ToDictionary(field => field.Key, field => field.Value?.ToString())).ToList();
    }

    private static FileFormatManager CreateService() => new([new TomlCatalogPlugin()]);
}

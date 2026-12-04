using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.FileFormat.Csv.Export;
using SkyCD.Plugin.Runtime.Managers;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class CsvCatalogPluginTests
{
    [Fact]
    public void GetExportFormats_ExposesCsvPluginMetadata()
    {
        var service = CreateService();

        var openFormats = service.GetOpenFormats();
        var exportFormats = service.GetExportFormats();

        Assert.DoesNotContain(openFormats, format => format.FormatId == "skycd-csv" && format.Extensions.Contains(".csv"));
        Assert.Contains(exportFormats, format => format.FormatId == "skycd-csv" && format.Extensions.Contains(".csv"));
    }

    [Fact]
    public async Task ReadAsync_RejectsInput()
    {
        var result = await new CsvCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-csv",
            Source = Stream.Null
        });

        Assert.False(result.Success);
        Assert.Null(result.Payload);
    }

    [Fact]
    public async Task WriteAsync_AcceptsJsonArrayPayload()
    {
        var service = CreateService();
        var payload = JsonSerializer.Deserialize<JsonElement>(
            """
            [
              { "nodeId":"10", "parentId":"", "kind":"folder", "name":"Docs", "sizeBytes":"0" },
              { "nodeId":"11", "parentId":"10", "kind":"file", "name":"readme.txt", "sizeBytes":"15" }
            ]
            """);

        await using var target = new MemoryStream();
        var result = await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-csv",
            Target = target,
            Payload = payload
        });

        Assert.True(result.Success);
        var text = Encoding.UTF8.GetString(target.ToArray());
        Assert.Contains("10,,folder,Docs,0", text);
        Assert.Contains("11,10,file,readme.txt,15", text);
    }

    [Fact]
    public async Task WriteAsync_AcceptsCatalogPayloadObjectWithNodes()
    {
        var service = CreateService();
        var payload = JsonSerializer.Deserialize<JsonElement>(
            """
            {
              "nodes": [
                { "NodeId":"1", "Kind":"folder", "Name":"Žąsis", "SizeBytes":0 },
                { "NodeId":"2", "ParentId":"1", "Kind":"file", "Name":"日本語", "SizeBytes":9007199254740993 }
              ],
              "customFields": [{ "id":"qa", "name":"QA", "type":"text" }],
              "virtualCollections": [{ "id":"qa-set", "name":"QA Set", "nodeIds":["2"] }]
            }
            """);

        await using var target = new MemoryStream();
        var result = await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-csv",
            Target = target,
            Payload = payload
        });

        Assert.True(result.Success, result.Error);
        var text = Encoding.UTF8.GetString(target.ToArray());
        Assert.Contains("1,,folder,Žąsis,0", text, StringComparison.Ordinal);
        Assert.Contains("2,1,file,日本語,9007199254740993", text, StringComparison.Ordinal);
        Assert.DoesNotContain("customFields", text, StringComparison.Ordinal);
        Assert.DoesNotContain("virtualCollections", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteAsync_QuotesMultilineNames()
    {
        await using var target = new MemoryStream();
        var write = await CreateService().WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-csv",
            Target = target,
            Payload = new List<Dictionary<string, object?>>
            {
                new() { ["NodeId"] = "file", ["Name"] = "Track, \"Live\"\nMix" }
            }
        });
        Assert.True(write.Success, write.Error);
        Assert.Contains("\"Track, \"\"Live\"\"\nMix\"", Encoding.UTF8.GetString(target.ToArray()));
    }

    private static FileFormatManager CreateService() => new([new CsvCatalogPlugin()]);
}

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
    [Theory]
    [InlineData("1,,file,\"report.txt\"junk,5")]
    [InlineData("1,,file,report.txt,\"5")]
    public async Task ReadAsync_RejectsMalformedQuotesAndIdentifiesRecord(string record)
    {
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes($"NodeId,ParentId,Kind,Name,SizeBytes\n{record}"));

        var result = await new CsvCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-csv",
            Source = source
        });

        Assert.False(result.Success);
        Assert.Contains("record 2", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReadAsync_PreservesEscapedQuotesAndNewlines()
    {
        const string csv = "NodeId,ParentId,Kind,Name,SizeBytes\n1,,file,\"first \"\"quoted\"\"\nsecond\",5\n";
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes(csv));

        var result = await new CsvCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-csv",
            Source = source
        });

        Assert.True(result.Success, result.Error);
        var row = Assert.Single(Assert.IsType<List<Dictionary<string, object?>>>(result.Payload));
        Assert.Equal("first \"quoted\"\nsecond", row["Name"]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ReadAsync_ValidatesUtf8WithOrWithoutBom(bool withBom, bool validUtf8)
    {
        const string catalog = "NodeId,ParentId,Kind,Name,SizeBytes\n1,,file,café.txt,42";
        var encoding = validUtf8 ? Encoding.UTF8 : Encoding.Latin1;
        var bytes = (withBom ? Encoding.UTF8.GetPreamble() : []).Concat(encoding.GetBytes(catalog)).ToArray();
        await using var source = new MemoryStream(bytes);

        var result = await new CsvCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-csv",
            Source = source
        });

        if (validUtf8)
        {
            Assert.True(result.Success, result.Error);
            var row = Assert.Single(Assert.IsType<List<Dictionary<string, object?>>>(result.Payload));
            Assert.Equal("café.txt", row["Name"]);
        }
        else
        {
            Assert.False(result.Success);
            Assert.Contains("invalid UTF-8", result.Error, StringComparison.Ordinal);
            Assert.Null(result.Payload);
        }
    }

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
    public async Task ReadAsync_SkipsBlankLinesBeforeHeader()
    {
        const string text = "\r\n \t\r\nNodeId,ParentId,Kind,Name,SizeBytes\r\n1,,folder,Movies,\r\n";
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes(text));

        var result = await new CsvCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-csv",
            Source = source
        });

        Assert.True(result.Success);
        var rows = Assert.IsType<List<Dictionary<string, object?>>>(result.Payload);
        Assert.Equal("Movies", Assert.Single(rows)["Name"]);
    }

    [Fact]
    public async Task ReadAndWriteAsync_PreservesHierarchyAndSizeFields()
    {
        var service = CreateService();
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Csv", "catalog-hierarchy.csv");

        await using var source = File.OpenRead(fixturePath);
        var readResult = await new CsvCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-csv",
            Source = source
        });

        Assert.True(readResult.Success);

        var rows = Assert.IsType<List<Dictionary<string, object?>>>(readResult.Payload);
        Assert.Equal(3, rows.Count);
        Assert.Equal("folder", rows[0]["Kind"]);
        Assert.Equal("2", rows[2]["ParentId"]);
        Assert.Equal("12345", rows[2]["SizeBytes"]);

        await using var target = new MemoryStream();
        var writeResult = await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-csv",
            Target = target,
            Payload = rows
        });

        Assert.True(writeResult.Success);
        var written = Encoding.UTF8.GetString(target.ToArray());
        Assert.Contains("NodeId,ParentId,Kind,Name,SizeBytes", written);
        Assert.Contains("\"Music, Archive\"", written);
        Assert.Contains("\"Track \"\"A\"\".mp3\"", written);

        target.Position = 0;
        var roundTripRead = await new CsvCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-csv",
            Source = target
        });

        Assert.True(roundTripRead.Success);
        var roundTripRows = Assert.IsType<List<Dictionary<string, object?>>>(roundTripRead.Payload);
        Assert.Equal("Track \"A\".mp3", roundTripRows[2]["Name"]);
    }

    [Fact]
    public async Task ReadAndWriteAsync_PreservesMultilineNames()
    {
        const string name = "line one\nline two\r\nline three, \"quoted\".txt";
        var service = CreateService();
        await using var target = new MemoryStream();
        var writeResult = await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-csv",
            Target = target,
            Payload = new List<Dictionary<string, object?>>
            {
                new() { ["NodeId"] = "file", ["Kind"] = "file", ["Name"] = name, ["SizeBytes"] = 42 },
                new() { ["NodeId"] = "next", ["Kind"] = "file", ["Name"] = "next.txt" }
            }
        });

        Assert.True(writeResult.Success);
        target.Position = 0;
        var readResult = await new CsvCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-csv",
            Source = target
        });

        Assert.True(readResult.Success);
        var rows = Assert.IsType<List<Dictionary<string, object?>>>(readResult.Payload);
        Assert.Collection(rows,
            row => Assert.Equal(name, row["Name"]),
            row => Assert.Equal("next.txt", row["Name"]));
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

    private static FileFormatManager CreateService()
    {
        return new FileFormatManager([new CsvCatalogPlugin()]);
    }
}

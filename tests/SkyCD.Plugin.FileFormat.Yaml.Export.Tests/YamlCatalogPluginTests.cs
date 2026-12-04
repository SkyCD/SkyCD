using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.FileFormat.Yaml.Export;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class YamlCatalogPluginTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ReadAsync_ValidatesUtf8WithOrWithoutBom(bool withBom, bool validUtf8)
    {
        const string catalog = """
                               schemaVersion: skycd.catalog.v1
                               payload:
                                 - nodeId: 1
                                   name: café.txt
                               """;
        var encoding = validUtf8 ? Encoding.UTF8 : Encoding.Latin1;
        var bytes = (withBom ? Encoding.UTF8.GetPreamble() : []).Concat(encoding.GetBytes(catalog)).ToArray();
        await using var source = new MemoryStream(bytes);

        var result = await new YamlCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-yaml",
            Source = source
        });

        if (validUtf8)
        {
            Assert.True(result.Success, result.Error);
            var row = Assert.Single(Assert.IsType<List<Dictionary<string, object?>>>(result.Payload));
            Assert.Equal("café.txt", row["name"]);
        }
        else
        {
            Assert.False(result.Success);
            Assert.Contains("invalid UTF-8", result.Error, StringComparison.Ordinal);
            Assert.Null(result.Payload);
        }
    }

    [Theory]
    [InlineData("schemaVersion: skycd.catalog.v1\nschemaVersion: skycd.catalog.v1\npayload: []", "schemaVersion")]
    [InlineData("schemaVersion: skycd.catalog.v1\npayload:\n  - nodeId: '1'\n    name: First\n    name: Second", "name")]
    public async Task ReadAsync_RejectsDuplicateMappingKeys(string yaml, string key)
    {
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes(yaml));

        var result = await new YamlCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-yaml",
            Source = source
        });
        Assert.False(result.Success);
        Assert.Contains("duplicate", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(key, result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void GetExportFormats_ExposesYamlExtensions()
    {
        var service = CreateService();

        var openFormats = service.GetOpenFormats();
        var exportFormats = service.GetExportFormats();

        Assert.DoesNotContain(openFormats, format =>
            format.FormatId == "skycd-yaml" &&
            format.Extensions.Contains(".yaml") &&
            format.Extensions.Contains(".yml"));
        Assert.Contains(exportFormats, format => format.FormatId == "skycd-yaml");
    }

    [Fact]
    public async Task ReadAndWriteAsync_RoundTripsFixture()
    {
        var service = CreateService();
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Yaml", "catalog-v1.yaml");

        await using var source = File.OpenRead(fixturePath);
        var readResult = await new YamlCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-yaml",
            Source = source
        });

        Assert.True(readResult.Success);
        var rows = Assert.IsType<List<Dictionary<string, object?>>>(readResult.Payload);
        Assert.Equal("track.mp3", rows[1]["name"]);

        await using var target = new MemoryStream();
        var writeResult = await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-yaml",
            Target = target,
            Payload = rows
        });

        Assert.True(writeResult.Success);
        var text = Encoding.UTF8.GetString(target.ToArray());
        Assert.Contains("schemaVersion: skycd.catalog.v1", text);
        Assert.Contains("payload:", text);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("Null")]
    [InlineData("NULL")]
    [InlineData("~")]
    public async Task ReadAndWriteAsync_PreservesNamesThatLookLikeNull(string name)
    {
        var service = CreateService();
        var rows = new List<Dictionary<string, object?>>
        {
            new() { ["nodeId"] = "file", ["kind"] = "file", ["name"] = name }
        };

        await using var target = new MemoryStream();
        var write = await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-yaml",
            Target = target,
            Payload = rows
        });

        Assert.True(write.Success, write.Error);
        target.Position = 0;
        var read = await new YamlCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-yaml",
            Source = target
        });

        Assert.True(read.Success, read.Error);
        var row = Assert.Single(Assert.IsType<List<Dictionary<string, object?>>>(read.Payload));
        Assert.Equal(name, row["name"]);
    }

    [Theory]
    [InlineData("notes*archive.txt")]
    [InlineData("prefix <<: suffix")]
    [InlineData("<<")]
    public async Task ReadAndWriteAsync_PreservesLiteralYamlMarkersInNames(string name)
    {
        var service = CreateService();
        await using var target = new MemoryStream();
        var writeResult = await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-yaml",
            Target = target,
            Payload = new List<Dictionary<string, object?>>
            {
                new() { ["nodeId"] = "file", ["kind"] = "file", ["name"] = name }
            }
        });

        Assert.True(writeResult.Success);
        target.Position = 0;
        var readResult = await new YamlCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-yaml",
            Source = target
        });

        Assert.True(readResult.Success);
        var rows = Assert.IsType<List<Dictionary<string, object?>>>(readResult.Payload);
        Assert.Equal(name, Assert.Single(rows)["name"]);
    }

    [Theory]
    [InlineData("{name: *defaults}")]
    [InlineData("{<< : {name: Root}}")]
    public async Task ReadAsync_ReturnsTypedError_ForUnsupportedConstructs(string row)
    {
        var unsupported = $"""
                           schemaVersion: skycd.catalog.v1
                           payload:
                             - {row}
                           """;
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes(unsupported));

        var result = await new YamlCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-yaml",
            Source = source
        });
        Assert.False(result.Success);
        Assert.Contains("YAML_UNSUPPORTED_CONSTRUCT", result.Error);
    }

    [Theory]
    [InlineData("\r")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\u0085")]
    [InlineData("\u2028")]
    [InlineData("\u2029")]
    public async Task ReadAndWriteAsync_PreservesFilenameLineSeparators(string separator)
    {
        var service = CreateService();
        var name = $"A{separator}B.txt";
        var rows = new List<Dictionary<string, object?>> { new() { ["nodeId"] = "file", ["name"] = name } };
        await using var target = new MemoryStream();
        await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-yaml",
            Target = target,
            Payload = rows
        });

        target.Position = 0;
        var read = await new YamlCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-yaml",
            Source = target
        });

        var row = Assert.Single(Assert.IsType<List<Dictionary<string, object?>>>(read.Payload));
        Assert.Equal(name, row["name"]);
    }

    [Fact]
    public async Task WriteAsync_RoundTripsNativeJsonRows()
    {
        var service = CreateService();
        using var json = JsonDocument.Parse("""
            [{"nodeId":"file","parentId":"","kind":"file","name":"File.txt","sizeBytes":42}]
            """);
        await using var target = new MemoryStream();
        var write = await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-yaml",
            Target = target,
            Payload = json.RootElement
        });

        Assert.True(write.Success, write.Error);
        target.Position = 0;
        var read = await new YamlCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-yaml",
            Source = target
        });

        Assert.True(read.Success, read.Error);
        var row = Assert.Single(Assert.IsType<List<Dictionary<string, object?>>>(read.Payload));
        Assert.Equal("file", row["nodeId"]);
        Assert.Equal("", row["parentId"]);
        Assert.Equal("file", row["kind"]);
        Assert.Equal("File.txt", row["name"]);
        Assert.Equal("42", row["sizeBytes"]);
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
        var plugin = new YamlCatalogPlugin();
        await using var target = new MemoryStream();

        var write = await plugin.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-yaml",
            Target = target,
            Payload = rows,
            PreserveInputOrder = preserveInputOrder
        });
        Assert.True(write.Success, write.Error);

        target.Position = 0;
        var read = await plugin.ReadAsync(new FileFormatReadRequest { FormatId = "skycd-yaml", Source = target });

        Assert.True(read.Success, read.Error);
        var written = Assert.IsType<List<Dictionary<string, object?>>>(read.Payload);
        Assert.Equal(new[] { firstNodeId, secondNodeId }, written.Select(row => row["nodeId"]).ToArray());
    }

    private static FileFormatManager CreateService()
    {
        return new FileFormatManager([new YamlCatalogPlugin()]);
    }
}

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
    [Theory]
    [InlineData("hierarchy = \"nested-tree\"", false)]
    [InlineData("hierarchy = true", false)]
    [InlineData("hierarchy = \"adjacency-list\"", true)]
    [InlineData("", true)]
    public async Task ReadAsync_ValidatesExplicitHierarchyStrategy(string declaration, bool expectedSuccess)
    {
        var catalog = $"""
                       [schema]
                       version = "skycd.catalog.v1"
                       {declaration}

                       [[nodes]]
                       nodeId = "root"
                       kind = "folder"
                       name = "Root"
                       """;
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes(catalog));

        var result = await new TomlCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-toml",
            Source = source
        });

        Assert.Equal(expectedSuccess, result.Success);
        if (expectedSuccess)
        {
            Assert.Single(Assert.IsType<List<Dictionary<string, object?>>>(result.Payload));
        }
        else
        {
            Assert.Equal("TOML_SCHEMA_ERROR: unsupported schema.hierarchy. Expected 'adjacency-list'.", result.Error);
            Assert.Null(result.Payload);
        }
    }

    [Fact]
    public async Task WriteAndReadAsync_PreservesUnicodeReplacementCharacter()
    {
        const string name = "caf\uFFFD.txt";
        var plugin = new TomlCatalogPlugin();
        await using var target = new MemoryStream();

        var write = await plugin.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-toml",
            Target = target,
            Payload = new List<Dictionary<string, object?>> { new() { ["nodeId"] = "1", ["name"] = name } }
        });
        Assert.True(write.Success, write.Error);
        target.Position = 0;

        var read = await plugin.ReadAsync(new FileFormatReadRequest { FormatId = "skycd-toml", Source = target });

        Assert.True(read.Success, read.Error);
        var row = Assert.Single(Assert.IsType<List<Dictionary<string, object?>>>(read.Payload));
        Assert.Equal(name, row["name"]);
    }

    [Fact]
    public void GetExportFormats_ExposesTomlMetadata()
    {
        var service = CreateService();

        var openFormats = service.GetOpenFormats();
        var exportFormats = service.GetExportFormats();

        Assert.DoesNotContain(openFormats, format => format.FormatId == "skycd-toml" && format.Extensions.Contains(".toml"));
        Assert.Contains(exportFormats, format => format.FormatId == "skycd-toml" && format.Extensions.Contains(".toml"));
    }

    [Fact]
    public async Task ReadAndWriteAsync_RoundTripsFixtureHierarchyAndMetadata()
    {
        var service = CreateService();
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Toml", "catalog-v1.toml");

        await using var source = File.OpenRead(fixturePath);
        var readResult = await new TomlCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-toml",
            Source = source
        });

        Assert.True(readResult.Success);
        var rows = Assert.IsType<List<Dictionary<string, object?>>>(readResult.Payload);
        Assert.Equal(2, rows.Count);
        Assert.Equal("1", rows[1]["parentId"]);
        Assert.Equal("16", rows[1]["sizeBytes"]);

        await using var target = new MemoryStream();
        var writeResult = await service.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-toml",
            Target = target,
            Payload = rows
        });

        Assert.True(writeResult.Success);
        var text = Encoding.UTF8.GetString(target.ToArray());
        Assert.Contains("[schema]", text);
        Assert.Contains("version = \"skycd.catalog.v1\"", text);
        Assert.Contains("hierarchy = \"adjacency-list\"", text);
        Assert.Contains("[[nodes]]", text);
    }

    [Fact]
    public async Task ReadAsync_WithMissingKeys_ShouldNotThrow()
    {
        var plugin = new TomlCatalogPlugin();
        var toml = @"
[schema]
version = ""skycd.catalog.v1""
hierarchy = ""adjacency-list""

[[nodes]]
name = ""Missing IDs""
";
        using var source = new MemoryStream(Encoding.UTF8.GetBytes(toml));
        var result = await plugin.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-toml",
            Source = source
        });

        Assert.True(result.Success, $"Should be successful but got error: {result.Error}");
        var rows = Assert.IsType<List<Dictionary<string, object?>>>(result.Payload);
        Assert.Single(rows);
        Assert.False(rows[0].ContainsKey("nodeId") && rows[0]["nodeId"] != null, "nodeId should be null or missing");
    }

    [Fact]
    public async Task ReadAsync_WithIntegerSizeBytes_ShouldWork()
    {
        var plugin = new TomlCatalogPlugin();
        var toml = @"
[schema]
version = ""skycd.catalog.v1""
hierarchy = ""adjacency-list""

[[nodes]]
nodeId = ""1""
name = ""Test""
sizeBytes = 123
";
        using var source = new MemoryStream(Encoding.UTF8.GetBytes(toml));
        var result = await plugin.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-toml",
            Source = source
        });

        Assert.True(result.Success, $"Should be successful but got error: {result.Error}");
        var rows = Assert.IsType<List<Dictionary<string, object?>>>(result.Payload);
        Assert.Equal("123", rows[0]["sizeBytes"]);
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
            FormatId = "skycd-toml",
            Target = target,
            Payload = json.RootElement
        });

        Assert.True(write.Success, write.Error);
        target.Position = 0;
        var read = await new TomlCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-toml",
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
    [InlineData("[{nodeId = \"file\", kind = \"file\", name = \"File.txt\", sizeBytes = 42}]", 1)]
    [InlineData("[]", 0)]
    public async Task ReadAsync_AcceptsInlineNodeTables(string nodes, int expectedCount)
    {
        var result = await ReadInlineNodesAsync(nodes);

        Assert.True(result.Success, result.Error);
        var rows = Assert.IsType<List<Dictionary<string, object?>>>(result.Payload);
        Assert.Equal(expectedCount, rows.Count);
        if (expectedCount > 0)
        {
            Assert.Equal("file", rows[0]["nodeId"]);
            Assert.Equal("File.txt", rows[0]["name"]);
            Assert.Equal("42", rows[0]["sizeBytes"]);
        }
    }

    [Theory]
    [InlineData("42")]
    [InlineData("[{nodeId = \"file\"}, 42]")]
    public async Task ReadAsync_RejectsInvalidNodesInsteadOfDroppingThem(string nodes)
    {
        var result = await ReadInlineNodesAsync(nodes);

        Assert.False(result.Success);
        Assert.Equal("TOML_SCHEMA_ERROR: nodes must be an array of tables.", result.Error);
    }

    private static async Task<FileFormatReadResult> ReadInlineNodesAsync(string nodes)
    {
        var toml = $"""
            nodes = {nodes}
            [schema]
            version = "skycd.catalog.v1"
            hierarchy = "adjacency-list"
            """;
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes(toml));
        return await new TomlCatalogPlugin().ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-toml",
            Source = source
        });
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
        var read = await plugin.ReadAsync(new FileFormatReadRequest { FormatId = "skycd-toml", Source = target });

        Assert.True(read.Success, read.Error);
        var written = Assert.IsType<List<Dictionary<string, object?>>>(read.Payload);
        Assert.Equal(new[] { firstNodeId, secondNodeId }, written.Select(row => row["nodeId"]).ToArray());
    }

    private static FileFormatManager CreateService()
    {
        return new FileFormatManager([new TomlCatalogPlugin()]);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.FileFormat.Yaml;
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
    public void GetOpenAndSaveFormats_ExposesYamlExtensions()
    {
        var service = CreateService();

        var openFormats = service.GetOpenFormats();
        var saveFormats = service.GetSaveFormats();

        Assert.Contains(openFormats, format =>
            format.FormatId == "skycd-yaml" &&
            format.Extensions.Contains(".yaml") &&
            format.Extensions.Contains(".yml"));
        Assert.Contains(saveFormats, format => format.FormatId == "skycd-yaml");
    }

    [Fact]
    public async Task ReadAndWriteAsync_RoundTripsFixture()
    {
        var service = CreateService();
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Yaml", "catalog-v1.yaml");

        await using var source = File.OpenRead(fixturePath);
        var readResult = await service.ReadAsync(new FileFormatReadRequest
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

    [Fact]
    public async Task ReadAsync_ReturnsTypedError_ForUnsupportedConstructs()
    {
        const string unsupported = """
                                   defaults: &defaults
                                     name: Root
                                   schemaVersion: skycd.catalog.v1
                                   payload:
                                     - <<: *defaults
                                       nodeId: "1"
                                       parentId: ""
                                       kind: folder
                                       sizeBytes: "0"
                                   """;
        var service = CreateService();
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes(unsupported));

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            service.ReadAsync(new FileFormatReadRequest
            {
                FormatId = "skycd-yaml",
                Source = source
            }));

        Assert.Contains("YAML_UNSUPPORTED_CONSTRUCT", exception.Message);
    }

    private static FileFormatManager CreateService()
    {
        return new FileFormatManager([new YamlCatalogPlugin()]);
    }
}

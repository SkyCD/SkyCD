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
        var read = await service.ReadAsync(new FileFormatReadRequest
        {
            FormatId = "skycd-yaml",
            Source = target
        });

        var row = Assert.Single(Assert.IsType<List<Dictionary<string, object?>>>(read.Payload));
        Assert.Equal(name, row["name"]);
    }

    private static FileFormatManager CreateService()
    {
        return new FileFormatManager([new YamlCatalogPlugin()]);
    }
}

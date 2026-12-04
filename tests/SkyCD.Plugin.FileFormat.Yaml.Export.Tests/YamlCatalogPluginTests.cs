using YamlDotNet.RepresentationModel;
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

    [Theory]
    [InlineData("null")]
    [InlineData("Null")]
    [InlineData("NULL")]
    [InlineData("~")]
    [InlineData("notes*archive.txt")]
    [InlineData("prefix <<: suffix")]
    [InlineData("<<")]
    [InlineData("line\rline")]
    [InlineData("line\nline")]
    [InlineData("line\r\nline")]
    [InlineData("line\u0085line")]
    [InlineData("line\u2028line")]
    [InlineData("line\u2029line")]
    public async Task WriteAsync_PreservesNamesAsYamlStrings(string name)
    {
        await using var target = new MemoryStream();
        var result = await CreateService().WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-yaml",
            Target = target,
            Payload = new List<Dictionary<string, object?>>
            {
                new() { ["nodeId"] = "file", ["kind"] = "file", ["name"] = name }
            }
        });

        Assert.True(result.Success, result.Error);
        target.Position = 0;
        var row = Assert.Single(ParseRows(target));
        Assert.Equal(name, row["name"]);
    }

    [Theory]
    [InlineData(false, "alpha", "beta")]
    [InlineData(true, "beta", "alpha")]
    public async Task WriteAsync_OrdersRowsByNodeIdUnlessInputOrderIsPreserved(
        bool preserveInputOrder, string firstNodeId, string secondNodeId)
    {
        await using var target = new MemoryStream();
        var result = await CreateService().WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-yaml",
            Target = target,
            Payload = new List<Dictionary<string, object?>>
            {
                new() { ["nodeId"] = "beta", ["kind"] = "file", ["name"] = "B.txt" },
                new() { ["nodeId"] = "alpha", ["kind"] = "file", ["name"] = "A.txt" }
            },
            PreserveInputOrder = preserveInputOrder
        });

        Assert.True(result.Success, result.Error);
        target.Position = 0;
        Assert.Equal(new[] { firstNodeId, secondNodeId }, ParseRows(target).Select(row => row["nodeId"]));
    }

    private static List<Dictionary<string, string?>> ParseRows(Stream output)
    {
        using var reader = new StreamReader(output);
        var yaml = new YamlStream();
        yaml.Load(reader);
        var root = Assert.IsType<YamlMappingNode>(Assert.Single(yaml.Documents).RootNode);
        var rows = Assert.IsType<YamlSequenceNode>(root.Children[new YamlScalarNode("payload")]);
        return rows.Children.Select(row => Assert.IsType<YamlMappingNode>(row).Children
            .ToDictionary(field => Assert.IsType<YamlScalarNode>(field.Key).Value!,
                field => Assert.IsType<YamlScalarNode>(field.Value).Value)).ToList();
    }

    private static FileFormatManager CreateService() => new([new YamlCatalogPlugin()]);
}

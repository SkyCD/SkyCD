using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommandDotNet;
using Couchbase.Lite;
using SkyCD.Plugin.Sample.CatalogFixture;
using SkyCD.Cli.Enum;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Cli;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Core.DependencyInjection;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed partial class CliHostTests
{
    [Fact]
    public async Task Convert_OnlyReplacesAnExistingOutputWithOverwritePermission()
    {
        using var workspace = new TestWorkspace();
        var inputPath = workspace.GetPath("catalog.ascd");
        var outputPath = workspace.GetPath("catalog.csv");
        await WriteAscdFixtureAsync(inputPath, """{"schemaVersion":"skycd.catalog.v1","payload":[]}""");
        await File.WriteAllTextAsync(outputPath, "existing output");
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);
        string[] command = ["convert", "--in", inputPath, "--out", outputPath, "--in-format", "legacy-ascd", "--format", "skycd-csv"];

        var protectedResult = await host.TryRunAsync(command);

        Assert.Equal(CliExitCodes.InvalidArguments, protectedResult.ExitCode);
        Assert.Contains("--overwrite", error.ToString(), StringComparison.Ordinal);
        Assert.Equal("existing output", await File.ReadAllTextAsync(outputPath));

        var overwriteResult = await host.TryRunAsync([.. command, "--overwrite"]);

        Assert.Equal(CliExitCodes.Success, overwriteResult.ExitCode);
        Assert.Contains("NodeId,ParentId,Kind,Name,SizeBytes", await File.ReadAllTextAsync(outputPath),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Convert_AscdToCsv_PreservesHierarchyAcrossPropertyCasings()
    {
        using var workspace = new TestWorkspace();
        var tempDirectory = workspace.Root;
        var inputPath = Path.Combine(tempDirectory, "catalog.ascd");
        var outputPath = Path.Combine(tempDirectory, "catalog.csv");
        await WriteAscdFixtureAsync(inputPath,
            """
            {
              "schemaVersion": "skycd.catalog.v1",
              "payload": [
                {
                  "nodeId": "library",
                  "parentId": "",
                  "kind": "Folder",
                  "name": "Library",
                  "sizeBytes": "0"
                },
                {
                  "NodeId": "track",
                  "ParentId": "library",
                  "Kind": "File",
                  "Name": "Track A.mp3",
                  "SizeBytes": 1234
                }
              ]
            }
            """,
            Encoding.UTF8);

        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync([
            "convert", "--in", inputPath, "--out", outputPath, "--in-format", "legacy-ascd", "--format", "skycd-csv"
        ]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.True(File.Exists(outputPath));
        var converted = await File.ReadAllTextAsync(outputPath, Encoding.UTF8);
        Assert.Contains("NodeId,ParentId,Kind,Name,SizeBytes", converted, StringComparison.Ordinal);
        Assert.Contains("library,,folder,Library,0", converted, StringComparison.Ordinal);
        Assert.Contains("track,library,file,Track A.mp3,1234", converted, StringComparison.Ordinal);
        Assert.DoesNotContain("Command failed", error.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Convert_InferredCsvUsesCatalogFormatAndExplicitCsvListStillExports()
    {
        using var workspace = new TestWorkspace();
        var inputPath = Path.Combine(workspace.Root, "catalog.ascd");
        var csvPath = Path.Combine(workspace.Root, "catalog.csv");
        var listPath = Path.Combine(workspace.Root, "list.csv");
        await WriteAscdFixtureAsync(inputPath, """
            {"schemaVersion":"skycd.catalog.v1","payload":[{"nodeId":"1","kind":"folder","name":"Movies"}]}
            """);

        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        await ConvertAsync(["convert", "--in", inputPath, "--out", csvPath, "--in-format", "legacy-ascd"]);
        Assert.StartsWith("NodeId,ParentId,Kind,Name,SizeBytes", await File.ReadAllTextAsync(csvPath));

        await ConvertAsync(["convert", "--in", inputPath, "--out", listPath, "--in-format", "legacy-ascd", "--format", "skycd-csv-list"]);
        Assert.StartsWith("Name,Path,Kind,SizeBytes,Modified,Description,Disk", await File.ReadAllTextAsync(listPath));

        async Task ConvertAsync(string[] args)
        {
            var result = await host.TryRunAsync(args);
            Assert.True(result.Handled);
            Assert.True(result.ExitCode == CliExitCodes.Success, error.ToString());
        }
    }

    [Theory]
    [InlineData("skycd-toml", "catalog.toml", "[[nodes]]\nnodeId = \"track-a\"")]
    [InlineData("skycd-yaml", "catalog.yaml", "kind: file")]
    public async Task Convert_Ascd_ToStructuredExports_WritesRows(
        string formatId, string fileName, string expectedMarker)
    {
        using var workspace = new TestWorkspace();
        var inputPath = workspace.GetPath("catalog.ascd");
        var tablePath = workspace.GetPath(fileName);
        await WriteAscdFixtureAsync(inputPath, """
            {
              "schemaVersion": "skycd.catalog.v1",
              "payload": [
                { "nodeId": "track-b", "parentId": "library", "kind": "file", "name": "B.mp3", "sizeBytes": 2 },
                { "nodeId": "track-a", "parentId": "library", "kind": "file", "name": "A.mp3", "sizeBytes": 1 }
              ]
            }
            """, Encoding.UTF8);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        var converted = await host.TryRunAsync([
            "convert", "--in", inputPath, "--out", tablePath, "--in-format", "legacy-ascd", "--format", formatId
        ]);
        Assert.Equal(CliExitCodes.Success, converted.ExitCode);
        var tableText = await File.ReadAllTextAsync(tablePath, Encoding.UTF8);
        Assert.Contains(".mp3", tableText, StringComparison.Ordinal);
        Assert.Contains(expectedMarker, tableText, StringComparison.Ordinal);
        Assert.True(tableText.IndexOf("track-a", StringComparison.Ordinal) <
                    tableText.IndexOf("track-b", StringComparison.Ordinal),
            $"Expected node ordering by nodeId, but got:{Environment.NewLine}{tableText}");


    }

    [Fact]
    public async Task Convert_InfersLegacySourceAndExportsItsCatalogHierarchy()
    {
        using var workspace = new TestWorkspace();
        const string listing = """
            # SkyCD Text Format (SCD)
            [1MB] [Disk]\Games\Doom.exe
            """;
        var inputPath = workspace.GetPath("catalog.scd");
        var outputPath = workspace.GetPath("catalog.csv");
        await File.WriteAllTextAsync(inputPath, listing);
        using var output = new StringWriter();
        using var error = new StringWriter();

        var converted = await new CliHost(output, error).TryRunAsync([
            "convert", "--in", inputPath, "--out", outputPath
        ]);

        Assert.True(converted.ExitCode == CliExitCodes.Success, error.ToString());
        var rows = (await File.ReadAllLinesAsync(outputPath)).Skip(1).Select(line => line.Split(',')).ToArray();
        var folder = Assert.Single(rows, row => row[3] == "Games");
        var file = Assert.Single(rows, row => row[3] == "Doom.exe");
        Assert.Equal(folder[0], file[1]);
        Assert.Equal(listing, await File.ReadAllTextAsync(inputPath));
    }

    [Fact]
    public async Task Convert_TaggedAscdToCsv_ReportsTagDefinitions()
    {
        using var workspace = new TestWorkspace();
        var inputPath = workspace.GetPath("tagged.ascd");
        var outputPath = workspace.GetPath("tagged.csv");
        await WriteAscdFixtureAsync(inputPath, """
            {
              "schemaVersion": "skycd.catalog.v1",
              "payload": {
                "nodes": [{"nodeId":"track","parentId":"library","kind":"File","name":"Track.mp3","sizeBytes":12}],
                "tagDefinitions": [{"id":"tag-favorites","name":"Favorites"}]
              }
            }
            """);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync([
            "convert", "--in", inputPath, "--out", outputPath, "--in-format", "legacy-ascd", "--format", "skycd-csv"
        ]);

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var converted = await File.ReadAllTextAsync(outputPath);
        Assert.Contains("track,library,file,Track.mp3,12", converted, StringComparison.Ordinal);
        Assert.Contains("cannot preserve catalog scope 'tagDefinitions' (1)", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Convert_AscdToCsv_ReportsDroppedCustomProperty(bool json)
    {
        using var workspace = new TestWorkspace();
        var inputPath = Path.Combine(workspace.Root, "catalog.ascd");
        var outputPath = Path.Combine(workspace.Root, "catalog.csv");
        await WriteAscdFixtureAsync(inputPath,
            """
            {"schemaVersion":"skycd.catalog.v1","payload":[
                {"nodeId":"file","parentId":"","kind":"file","name":"File.txt","sizeBytes":42,
                 "properties":{"X-QA":"value"}}
            ]}
            """);

        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);
        var args = new List<string>
        {
            "convert", "--in", inputPath, "--out", outputPath, "--in-format", "legacy-ascd", "--format", "skycd-csv"
        };
        if (json)
        {
            args.Add("--json");
        }

        var result = await host.TryRunAsync(args.ToArray());

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.DoesNotContain("X-QA", await File.ReadAllTextAsync(outputPath), StringComparison.Ordinal);
        if (json)
        {
            using var document = JsonDocument.Parse(output.ToString());
            Assert.Contains(document.RootElement.GetProperty("dataLoss").EnumerateArray(),
                item => item.GetProperty("name").GetString()!.Contains("X-QA", StringComparison.Ordinal) &&
                        item.GetProperty("affectedCount").GetInt32() == 1);
        }
        else
        {
            Assert.Contains("Warning:", error.ToString(), StringComparison.Ordinal);
            Assert.Contains("X-QA", error.ToString(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Convert_AscdToCsv_PreservesRowsAndReportsCatalogLoss(bool jsonOutput)
    {
        using var workspace = new TestWorkspace();
        var inputPath = Path.Combine(workspace.Root, "catalog.ascd");
        var outputPath = Path.Combine(workspace.Root, "catalog.csv");
        await WriteAscdFixtureAsync(inputPath,
            """
            {
              "schemaVersion":"skycd.catalog.v1",
              "payload":{
                "nodes":[
                  {"NodeId":"1","Kind":"folder","Name":"Å½Ä…sis","SizeBytes":0},
                  {"NodeId":"2","ParentId":"1","Kind":"file","Name":"æ—¥æœ¬èªž","SizeBytes":9007199254740993,"Properties":{"Description":"synthetic"}}
                ],
                "customFields":[{"id":"qa","name":"QA","type":"text"}],
                "virtualCollections":[{"id":"qa-set","name":"QA Set","nodeIds":["2"]}]
              }
            }
            """);

        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        string[] args = [
            "convert", "--in", inputPath, "--out", outputPath, "--in-format", "legacy-ascd", "--format", "skycd-csv"
        ];
        if (jsonOutput)
        {
            args = [.. args, "--json"];
        }

        var result = await host.TryRunAsync(args);

        Assert.True(result.Handled);
        Assert.True(result.ExitCode == CliExitCodes.Success, error.ToString());
        var converted = await File.ReadAllTextAsync(outputPath, Encoding.UTF8);
        Assert.Contains("1,,folder,Å½Ä…sis,0", converted, StringComparison.Ordinal);
        Assert.Contains("2,1,file,æ—¥æœ¬èªž,9007199254740993", converted, StringComparison.Ordinal);
        Assert.DoesNotContain("customFields", converted, StringComparison.Ordinal);
        Assert.DoesNotContain("virtualCollections", converted, StringComparison.Ordinal);
        if (jsonOutput)
        {
            using var document = JsonDocument.Parse(output.ToString());
            var dataLoss = document.RootElement.GetProperty("dataLoss").EnumerateArray().ToArray();
            Assert.Contains(dataLoss, item =>
                item.GetProperty("name").GetString()!.Contains("Description", StringComparison.Ordinal));
            Assert.Contains(dataLoss, item => item.GetProperty("name").GetString() == "customFields");
            Assert.Contains(dataLoss, item => item.GetProperty("name").GetString() == "virtualCollections");
        }
        else
        {
            Assert.Contains("Warning:", error.ToString(), StringComparison.Ordinal);
            Assert.Contains("Description", error.ToString(), StringComparison.Ordinal);
            Assert.Contains("customFields", error.ToString(), StringComparison.Ordinal);
            Assert.Contains("virtualCollections", error.ToString(), StringComparison.Ordinal);
        }
    }
}

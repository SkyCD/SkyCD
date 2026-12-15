using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Cli.Enum;
using SkyCD.Cli.Mcp;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.Feature.LicenseInventory;
#endif
using SkyCD.Plugin.Sample.HostFixture;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class CliMcpBridgeTests
{
    [Fact]
    public async Task ListTools_IncludesBuiltInCommands()
    {
        var bridge = new CliMcpBridge();

        var tools = await bridge.ListToolsAsync();

        Assert.Contains(tools, tool => tool.Name.Equals("skycd.open", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(tools, tool => tool.Name.Equals("skycd.convert", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(tools, tool => tool.Name.Equals("skycd.fileformats.list", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(tools, tool => tool.Name.Equals("skycd.plugins.list", StringComparison.OrdinalIgnoreCase));
        Assert.All(tools, tool => Assert.StartsWith("http://127.0.0.1:", tool.Url, StringComparison.OrdinalIgnoreCase));

        var openTool = Assert.Single(tools, tool => tool.Name.Equals("skycd.open", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("catalog file", openTool.Description);
        Assert.Equal("Open command result.", openTool.OutputSchema["description"]?.GetValue<string>());
        Assert.NotNull(openTool.OutputSchema["properties"]?["file"]);
    }

    [Theory]
    [InlineData(false)]
#if MARKETPLACE_CONFORMANCE
    [InlineData(true)]
#endif
    public async Task InvokeTool_ExecutesAnAdvertisedPluginCommand(bool marketplace)
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.CreateDirectory("plugin-state"));
        var repositories = new RepositoryManager(database);
        var manager = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance),
            new DiscoveredPluginFactory(), (IRepository<PluginDocument>)repositories.For<PluginDocument>());
        var pluginPath = workspace.CreateDirectory("plugins");
        var assemblyPath = typeof(HostFixtureCliCommand).Assembly.Location;
#if MARKETPLACE_CONFORMANCE
        if (marketplace)
        {
            assemblyPath = typeof(LicensesListCommand).Assembly.Location;
        }
#endif
        File.Copy(assemblyPath, Path.Combine(pluginPath, Path.GetFileName(assemblyPath)));
        var version = new Version(3, 0, 0);
        var pluginId = marketplace ? "SkyCD.Plugin.Accounts" : "skycd.translation";
        var toolName = marketplace ? "skycd.licenses" : "skycd.fixture-records";
        var collection = marketplace ? "licenses" : "records";
        manager.Discover(pluginPath, version);

        var bridge = new CliMcpBridge((stdout, stderr) => new CliHost(stdout, stderr, manager));
        try
        {
            var tools = await bridge.ListToolsAsync();
            var tool = Assert.Single(tools, item => item.Name == toolName);
            var input = new Dictionary<string, JsonNode?>
            {
                ["args"] = marketplace ? new JsonArray("--store", workspace.GetPath("inventory.json")) : new JsonArray()
            };

            var result = await bridge.InvokeToolAsync(tool.Name, input);

            Assert.True(result.Success, result.Error);
            Assert.Empty(Assert.IsType<JsonArray>(result.Data?[collection]));

            manager.SavePluginEnabledStates([(pluginId, false)]);
            manager.Discover(pluginPath, version);

            Assert.DoesNotContain(await bridge.ListToolsAsync(), item => item.Name == tool.Name);
            var disabled = await bridge.InvokeToolAsync(tool.Name, input);
            Assert.False(disabled.Success);
            Assert.Equal((int)CliExitCodes.InvalidArguments, disabled.ExitCode);
        }
        finally
        {
            manager.Discover(null, version);
        }
    }

    [Fact]
    public async Task InvokeTool_Open_ReturnsStructuredSuccess()
    {
        using var workspace = new TestWorkspace();
        var tempDirectory = workspace.Root;
        var inputPath = Path.Combine(tempDirectory, "catalog.ascd");
        await CliHostTests.WriteAscdFixtureAsync(inputPath);

        var bridge = new CliMcpBridge();
        var result = await bridge.InvokeToolAsync("skycd.open", new Dictionary<string, JsonNode?>
        {
            ["file"] = inputPath,
            ["format"] = "legacy-ascd"
        });

        Assert.True(result.Success);
        Assert.Equal((int)CliExitCodes.Success, result.ExitCode);
        Assert.NotNull(result.Data);
        var successNode = result.Data!["success"];
        Assert.NotNull(successNode);
        Assert.True(successNode!.GetValue<bool>());
        Assert.Equal("open", result.Data["command"]?.GetValue<string>());
    }

    [Fact]
    public async Task InvokeTool_UnknownTool_ReturnsNormalizedError()
    {
        var bridge = new CliMcpBridge();

        var result = await bridge.InvokeToolAsync("skycd.unknown");

        Assert.False(result.Success);
        Assert.Equal((int)CliExitCodes.InvalidArguments, result.ExitCode);
        Assert.Contains("Unknown tool", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InvokeTool_PluginsList_ReturnsStructuredJsonWithoutRawOutput()
    {
        var bridge = new CliMcpBridge();

        var result = await bridge.InvokeToolAsync("skycd.plugins.list");

        Assert.True(result.Success);
        Assert.Equal((int)CliExitCodes.Success, result.ExitCode);
        Assert.NotNull(result.Data);
        Assert.Null(result.Data!["rawOutput"]);
        Assert.NotNull(result.Data["plugins"]);
        Assert.NotNull(result.Data["cliCommands"]);
    }

    [Fact]
    public async Task InvokeTool_FileFormatsList_ReturnsParsedJsonArrayNotStringOutput()
    {
        var bridge = new CliMcpBridge();

        var result = await bridge.InvokeToolAsync("skycd.fileformats.list");

        Assert.True(result.Success);
        Assert.Equal((int)CliExitCodes.Success, result.ExitCode);
        Assert.NotNull(result.Data);
        Assert.Null(result.Data!["rawOutput"]);
        Assert.Null(result.Data["output"]);
        Assert.NotNull(result.Data["data"]);
    }

}

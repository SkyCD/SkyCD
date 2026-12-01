using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Cli.Enum;
using SkyCD.Cli.Mcp;
using SkyCD.Core.DependencyInjection;
using SkyCD.Couchbase;
using SkyCD.Couchbase.Repository;
using SkyCD.Plugin.InternetSource.Core;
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

    [Fact]
    public async Task InvokeTool_ExecutesAnAdvertisedPluginCommand()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.CreateDirectory("plugin-state"));
        var repositories = new RepositoryManager(database);
        var manager = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance),
            new DiscoveredPluginFactory(), (IRepository<PluginDocument>)repositories.For<PluginDocument>());
        var pluginPath = workspace.CreateDirectory("plugins");
        var assemblyPath = typeof(LicensesListCommand).Assembly.Location;
        File.Copy(assemblyPath, Path.Combine(pluginPath, Path.GetFileName(assemblyPath)));
        var version = new Version(3, 0, 0);
        const string pluginId = "SkyCD.Plugin.Accounts";
        manager.Discover(pluginPath, version);

        var bridge = new CliMcpBridge();
        await bridge.ListToolsAsync();
        var previousManager = ServiceProvider.Resolve<PluginManager>();
        ServiceProvider.RegisterInstance(manager);
        try
        {
            ServiceProvider.ReregisterPluginsService();
            var tools = await bridge.ListToolsAsync();
            var tool = Assert.Single(tools, item => item.Name == "skycd.licenses");
            var input = new Dictionary<string, JsonNode?>
            {
                ["args"] = new JsonArray("--store", workspace.GetPath("inventory.json"))
            };

            var result = await bridge.InvokeToolAsync(tool.Name, input);

            Assert.True(result.Success, result.Error);
            Assert.Empty(Assert.IsType<JsonArray>(result.Data?["licenses"]));

            manager.SavePluginEnabledStates([(pluginId, false)]);
            manager.Discover(pluginPath, version);
            ServiceProvider.ReregisterPluginsService();

            Assert.DoesNotContain(await bridge.ListToolsAsync(), item => item.Name == tool.Name);
            var disabled = await bridge.InvokeToolAsync(tool.Name, input);
            Assert.False(disabled.Success);
            Assert.Equal((int)CliExitCodes.InvalidArguments, disabled.ExitCode);
        }
        finally
        {
            ServiceProvider.RegisterInstance(previousManager);
            ServiceProvider.ReregisterPluginsService();
            manager.Discover(null, version);
        }
    }

    [Fact]
    public async Task InvokeTool_Open_ReturnsStructuredSuccess()
    {
        using var workspace = new TestWorkspace();
        var tempDirectory = workspace.Root;
        var inputPath = Path.Combine(tempDirectory, "catalog.json");
        await File.WriteAllTextAsync(
            inputPath,
            """
            {
              "schemaVersion": "skycd.catalog.v1",
              "payload": []
            }
            """,
            Encoding.UTF8);

        var bridge = new CliMcpBridge();
        var result = await bridge.InvokeToolAsync("skycd.open", new Dictionary<string, JsonNode?>
        {
            ["file"] = inputPath,
            ["format"] = "skycd-json"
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

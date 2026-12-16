using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Cli.Enum;
using SkyCD.Cli.Automation;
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

public sealed class CliCommandServiceTests
{
    [Fact]
    public void AvailableCommands_IncludesJsonBuiltInCommands()
    {
        var bridge = new CliCommandService();

        var tools = bridge.AvailableCommands;

        Assert.Contains(tools, tool => tool.CommandPath.Equals("open", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(tools, tool => tool.CommandPath.Equals("convert", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(tools, tool => tool.CommandPath.Equals("fileformats list", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(tools, tool => tool.CommandPath.Equals("plugins list", StringComparison.OrdinalIgnoreCase));

        Assert.DoesNotContain(tools, command => command.CommandPath is "fileformats" or "plugins");

        var openTool = Assert.Single(tools, tool => tool.CommandPath.Equals("open", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("catalog file", openTool.Description);
        Assert.Equal("Open command result.", openTool.OutputSchema["description"]?.GetValue<string>());
        Assert.NotNull(openTool.OutputSchema["properties"]?["file"]);
    }

    [Theory]
    [InlineData(false)]
#if MARKETPLACE_CONFORMANCE
    [InlineData(true)]
#endif
    public async Task Execute_ExecutesAnAdvertisedPluginCommand(bool marketplace)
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
        var toolName = marketplace ? "licenses" : "fixture-records";
        var collection = marketplace ? "licenses" : "records";
        manager.Discover(pluginPath, version);

        var bridge = new CliCommandService(manager);
        try
        {
            var tools = bridge.AvailableCommands;
            var tool = Assert.Single(tools, item => item.CommandPath == toolName);
            Assert.DoesNotContain(tools, command => command.CommandPath == "fixture-text");
            Assert.False((await bridge.ExecuteAsync("fixture-text")).Success);
            var input = new Dictionary<string, JsonNode?>
            {
                ["args"] = marketplace ? new JsonArray("--store", workspace.GetPath("inventory.json")) : new JsonArray()
            };

            var result = await bridge.ExecuteAsync(tool.CommandPath, input);

            Assert.True(result.Success, result.Error);
            Assert.Empty(Assert.IsType<JsonArray>(result.Data?[collection]));

            manager.SavePluginEnabledStates([(pluginId, false)]);
            manager.Discover(pluginPath, version);

            Assert.DoesNotContain(bridge.AvailableCommands, item => item.CommandPath == tool.CommandPath);
            var disabled = await bridge.ExecuteAsync(tool.CommandPath, input);
            Assert.False(disabled.Success);
            Assert.Equal((int)CliExitCodes.InvalidArguments, disabled.ExitCode);
        }
        finally
        {
            manager.Discover(null, version);
        }
    }

    [Fact]
    public async Task Execute_Open_ReturnsStructuredSuccess()
    {
        using var workspace = new TestWorkspace();
        var tempDirectory = workspace.Root;
        var inputPath = Path.Combine(tempDirectory, "catalog.ascd");
        await CliHostTests.WriteAscdFixtureAsync(inputPath);

        var bridge = new CliCommandService();
        var result = await bridge.ExecuteAsync("open", new Dictionary<string, JsonNode?>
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
    public async Task Execute_UnknownTool_ReturnsNormalizedError()
    {
        var bridge = new CliCommandService();

        var result = await bridge.ExecuteAsync("unknown");

        Assert.False(result.Success);
        Assert.Equal((int)CliExitCodes.InvalidArguments, result.ExitCode);
        Assert.Contains("Unknown command", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Execute_PluginsList_ReturnsStructuredJsonWithoutRawOutput()
    {
        var bridge = new CliCommandService();

        var result = await bridge.ExecuteAsync("plugins list");

        Assert.True(result.Success);
        Assert.Equal((int)CliExitCodes.Success, result.ExitCode);
        Assert.NotNull(result.Data);
        Assert.Null(result.Data!["rawOutput"]);
        Assert.NotNull(result.Data["plugins"]);
        Assert.NotNull(result.Data["cliCommands"]);
    }

    [Fact]
    public async Task Execute_FileFormatsList_ReturnsParsedJsonArrayNotStringOutput()
    {
        var bridge = new CliCommandService();

        var result = await bridge.ExecuteAsync("fileformats list");

        Assert.True(result.Success);
        Assert.Equal((int)CliExitCodes.Success, result.ExitCode);
        Assert.NotNull(result.Data);
        Assert.Null(result.Data!["rawOutput"]);
        Assert.Null(result.Data["output"]);
        Assert.NotNull(result.Data["data"]);
    }

}

using SkyCD.Plugin.Runtime.Hosting;
using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Cli.Enum;
using SkyCD.Cli.Automation;
using SkyCD.SDK.Console;
using SkyCD.SDK.Console.Exceptions;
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
        Assert.NotNull(openTool.InputSchema["properties"]?["file"]);
        Assert.Null(openTool.InputSchema["properties"]?["context"]);
        Assert.Null(openTool.InputSchema["properties"]?["console"]);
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
            new AssembliesListFactory(PluginRuntimeProfile.Default),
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
        var version = new NuGetVersion(3, 0, 0);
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
            await Assert.ThrowsAsync<ConsoleCommandExecutionException>(() => bridge.ExecuteAsync("fixture-text"));
            var input = new Dictionary<string, JsonNode?>
            {
                ["args"] = marketplace ? new JsonArray("--store", workspace.GetPath("inventory.json")) : new JsonArray()
            };

            var result = await bridge.ExecuteAsync(tool.CommandPath, input);

            Assert.Empty(Assert.IsType<JsonArray>(result?[collection]));

            if (!marketplace)
            {
                var failure = await Assert.ThrowsAsync<ConsoleCommandExecutionException>(() =>
                    bridge.ExecuteAsync(tool.CommandPath, new Dictionary<string, JsonNode?> { ["fail"] = true }));
                Assert.Equal(3, failure.ExitCode);
                Assert.Contains("Records unavailable.", failure.Diagnostic, StringComparison.Ordinal);
                Assert.Equal("unavailable", failure.JsonOutput?["error"]?.GetValue<string>());

                var unstructuredFailure = await Assert.ThrowsAsync<ConsoleCommandExecutionException>(() =>
                    bridge.ExecuteAsync(tool.CommandPath, new Dictionary<string, JsonNode?>
                    {
                        ["fail"] = true,
                        ["invalid-json"] = true
                    }));
                Assert.Equal(3, unstructuredFailure.ExitCode);
                Assert.Null(unstructuredFailure.JsonOutput);
                Assert.Contains("Records unavailable.", unstructuredFailure.Diagnostic, StringComparison.Ordinal);
            }

            manager.SavePluginEnabledStates([(pluginId, false)]);
            manager.Discover(pluginPath, version);

            Assert.DoesNotContain(bridge.AvailableCommands, item => item.CommandPath == tool.CommandPath);
            var disabled = await Assert.ThrowsAsync<ConsoleCommandExecutionException>(
                () => bridge.ExecuteAsync(tool.CommandPath, input));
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
            ["format"] = "advanced-skycd"
        });

        Assert.NotNull(result);
        var successNode = result["success"];
        Assert.NotNull(successNode);
        Assert.True(successNode!.GetValue<bool>());
        Assert.Equal("open", result["command"]?.GetValue<string>());
    }

    [Fact]
    public async Task Execute_UnknownCommand_ThrowsWithExitCode()
    {
        var bridge = new CliCommandService();

        var failure = await Assert.ThrowsAsync<ConsoleCommandExecutionException>(() => bridge.ExecuteAsync("unknown"));

        Assert.Equal((int)CliExitCodes.InvalidArguments, failure.ExitCode);
        Assert.Contains("Unknown command", failure.Diagnostic, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Execute_OpenWithoutFile_ThrowsWithClientMessage()
    {
        var commands = new CliCommandService();

        var failure = await Assert.ThrowsAsync<ConsoleCommandExecutionException>(() => commands.ExecuteAsync("open"));

        Assert.Equal("open", failure.CommandPath);
        Assert.Equal((int)CliExitCodes.InvalidArguments, failure.ExitCode);
        Assert.Equal("Provide the required file argument.", failure.ClientMessage);
    }

    [Fact]
    public async Task Execute_PluginsList_ReturnsStructuredJsonWithoutRawOutput()
    {
        var bridge = new CliCommandService();

        var result = await bridge.ExecuteAsync("plugins list");

        Assert.IsType<JsonArray>(result?["plugins"]);
        Assert.IsType<JsonArray>(result?["cliCommands"]);
    }

    [Fact]
    public async Task Execute_FileFormatsList_ReturnsJsonArray()
    {
        var bridge = new CliCommandService();

        var result = await bridge.ExecuteAsync("fileformats list");

        Assert.IsType<JsonArray>(result);
    }

}

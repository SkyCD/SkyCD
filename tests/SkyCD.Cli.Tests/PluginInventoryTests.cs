using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using CommandDotNet;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Cli.Console.Plugins;
using SkyCD.Cli.Enum;
using SkyCD.Cli.Execution;
using SkyCD.Couchbase;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.Cli;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class PluginInventoryTests
{
    [Fact]
    public async Task PluginsList_IncludesDisabledAndInactivePluginsWithoutAdvertisingTheirCommands()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(database);
        var manager = new PluginManager(
            NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance),
            new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var active = Plugin("fixture.active", new ActiveCommand());
        var disabled = Plugin("fixture.disabled", new DisabledCommand(), active.Id);
        var blocked = Plugin("fixture.blocked", new DisabledCommand(), "missing-dependency");
        manager.SavePluginEnabledStates([(blocked.Id, true)]);
        manager.ApplyDiscovery(new PluginDiscovery([active, disabled, blocked], []));

        var activePlugins = manager.Plugins.ToArray();
        using var registry = new CliContributionRegistry();
        registry.Register(activePlugins.SelectMany(plugin => plugin.Capabilities).OfType<ICliPluginCapability>());
        var inventory = CliPluginInventoryEntry.Capture(manager, activePlugins);
        using var output = new StringWriter();

        var exitCode = await PluginsListSubcommand.ExecutePluginsListAsync(
            output, true, new JsonSerializerOptions(), registry, new FileFormatManager([]), inventory, null);

        Assert.Equal(CliExitCodes.Success, exitCode);
        using var document = JsonDocument.Parse(output.ToString());
        var plugins = document.RootElement.GetProperty("plugins").EnumerateArray().ToDictionary(
            plugin => plugin.GetProperty("PluginId").GetString()!,
            plugin => plugin.GetProperty("Status").GetString());
        Assert.Equal(3, plugins.Count);
        Assert.Equal("active", plugins[active.Id]);
        Assert.Equal("disabled", plugins[disabled.Id]);
        Assert.Equal("inactive", plugins[blocked.Id]);
        var commands = document.RootElement.GetProperty("cliCommands").EnumerateArray();
        Assert.Equal("fixture-active", Assert.Single(commands).GetString());
        Assert.Same(active, Assert.Single(manager.Plugins));

        using var text = new StringWriter();
        await PluginsListSubcommand.ExecutePluginsListAsync(
            text, false, new JsonSerializerOptions(), registry, new FileFormatManager([]), inventory, null);
        Assert.Contains("fixture.disabled (fixture.disabled) [disabled]", text.ToString(), StringComparison.Ordinal);
    }

    private static DiscoveredPlugin Plugin(string id, ICliPluginCapability command, params string[] dependencies) => new()
    {
        Id = id,
        Name = id,
        Version = new Version(1, 0),
        MinHostVersion = new Version(3, 0),
        FileName = id + ".dll",
        Capabilities = [command],
        RequiredPluginIds = dependencies
    };

    [Command("fixture-active")]
    private sealed class ActiveCommand : ICliPluginCapability
    {
        [DefaultCommand]
        public int Execute() => 0;
    }

    [Command("fixture-disabled")]
    private sealed class DisabledCommand : ICliPluginCapability
    {
        [DefaultCommand]
        public int Execute() => 0;
    }
}

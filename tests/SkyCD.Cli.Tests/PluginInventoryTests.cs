using SkyCD.Plugin.Runtime.Hosting;
using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using NuGet.Versioning;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using CommandDotNet;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Cli.Console.Plugins;
using ExitCodes = SkyCD.Extensions.CommandDotNet.Execution.ExitCodes;
using SkyCD.Extensions.CommandDotNet.Output;
using SkyCD.Cli.Execution;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Console;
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
            new AssembliesListFactory(PluginRuntimeProfile.Default),
            new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var active = Plugin("fixture.active", new ActiveCommand());
        var disabled = Plugin("fixture.disabled", new DisabledCommand(), active.Id);
        var blocked = Plugin("fixture.blocked", new DisabledCommand(), "missing-dependency");
        manager.SavePluginEnabledStates([(blocked.Id, true)]);
        manager.ApplyDiscovery(new PluginDiscovery([active, disabled, blocked], []));

        var activePlugins = manager.Plugins.ToArray();
        using var registry = new CliContributionRegistry();
        registry.Register(activePlugins.SelectMany(plugin => plugin.Capabilities).OfType<IConsolePluginCapability>());
        var inventory = CliPluginInventoryEntry.Capture(manager, activePlugins);
        using var output = new StringWriter();

        var exitCode = await PluginsListSubcommand.ExecutePluginsListAsync(
            output, true, OutputFormat.Json(), registry, new FileFormatManager([]), inventory, null);

        Assert.Equal(ExitCodes.Success, exitCode);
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
            text, false, OutputFormat.Json(), registry, new FileFormatManager([]), inventory, null);
        Assert.Contains("fixture.disabled (fixture.disabled) [disabled]", text.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SuccessfulPluginCommandDoesNotSynthesizeJson()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(database);
        var manager = new PluginManager(
            NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(PluginRuntimeProfile.Default),
            new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        manager.ApplyDiscovery(new PluginDiscovery([Plugin("fixture.active", new ActiveCommand())], []));
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error, manager);

        var result = await host.TryRunAsync(["fixture-active", "--json"]);

        Assert.True(result.Handled);
        Assert.Equal(ExitCodes.Success, result.ExitCode);
        Assert.Empty(output.ToString());
        Assert.Empty(error.ToString());
    }

    [Fact]
    public async Task BuiltInCommandCollisionReturnsConfigurationErrorForTheAffectedCommand()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(database);
        var manager = new PluginManager(
            NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(PluginRuntimeProfile.Default),
            new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var conflictingCommand = new ConflictingOpenCommand();
        manager.ApplyDiscovery(new PluginDiscovery([Plugin("fixture.open", conflictingCommand)], []));
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error, manager);
        var file = workspace.GetPath("catalog.json");
        await File.WriteAllTextAsync(file, """{"schemaVersion":"skycd.catalog.v1","payload":[]}""");

        var result = await host.TryRunAsync(["open", file]);

        Assert.True(result.Handled);
        Assert.Equal(ExitCodes.ConfigurationError, result.ExitCode);
        Assert.Contains("CLI command collision on 'open' between 'SkyCD.App' and 'SkyCD.Cli.Tests'",
            error.ToString(), StringComparison.Ordinal);
        Assert.Empty(output.ToString());
        Assert.False(conflictingCommand.WasCalled);

        error.GetStringBuilder().Clear();
        var inventory = await host.TryRunAsync(["plugins", "list"]);
        Assert.Equal(ExitCodes.Success, inventory.ExitCode);
        Assert.Empty(error.ToString());
    }

    private static DiscoveredPlugin Plugin(string id, IConsolePluginCapability command, params string[] dependencies) => new()
    {
        Id = id,
        Name = id,
        Version = new Version(1, 0),
        MinHostVersion = new NuGetVersion(3, 0, 0),
        FileName = id + ".dll",
        Capabilities = [command],
        RequiredPluginIds = dependencies
    };

    [Command("fixture-active")]
    private sealed class ActiveCommand : IConsolePluginCapability
    {
        [DefaultCommand]
        public int Execute() => 0;
    }

    [Command("fixture-disabled")]
    private sealed class DisabledCommand : IConsolePluginCapability
    {
        [DefaultCommand]
        public int Execute() => 0;
    }

    [Command("open")]
    private sealed class ConflictingOpenCommand : IConsolePluginCapability
    {
        public bool WasCalled { get; private set; }

        [DefaultCommand]
        public int Execute()
        {
            WasCalled = true;
            return 0;
        }
    }
}

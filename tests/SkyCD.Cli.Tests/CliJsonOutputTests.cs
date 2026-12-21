using CommandDotNet;
using SkyCD.SDK.Console;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class CliJsonOutputTests
{
    [Command("sync")]
    private sealed class SyncStub : IConsolePluginCapability
    {
        [Subcommand] public JetBrainsStub JetBrains { get; } = new();
    }

    [Command("jetbrains")]
    private sealed class JetBrainsStub : IConsolePluginCapability, IConsoleCommandJsonOutput
    {
        public bool JsonOutput { get; set; }
    }

    [Fact]
    public void ApplyJsonOutput_SetsFlagOnSupportingCommands()
    {
        var command = new JetBrainsStub();
        CliHost.ApplyJsonOutput(command, jsonOutput: true);
        Assert.True(command.JsonOutput);
    }

    [Fact]
    public void ApplyJsonOutput_IgnoresCommandsWithoutSupport()
    {
        var command = new SyncStub();
        CliHost.ApplyJsonOutput(command, jsonOutput: true);
        var exception = Record.Exception(() => CliHost.ApplyJsonOutput(new object(), jsonOutput: true));
        Assert.Null(exception);
        Assert.False(command.JetBrains.JsonOutput);
    }

    [Fact]
    public void Registry_ResolvesNestedPluginCommandPaths()
    {
        using var registry = new CliContributionRegistry();
        var sync = new SyncStub();
        registry.Register([sync, sync.JetBrains]);
        Assert.Contains("sync", registry.CommandPaths);
        Assert.Contains("sync jetbrains", registry.CommandPaths);

        var nested = registry.ResolveCommand(["sync", "jetbrains"], out var nestedTokens);

        Assert.NotNull(nested);
        Assert.Equal("sync jetbrains", nested.CommandPath);
        Assert.Equal(2, nestedTokens);

        var root = registry.ResolveCommand(["sync", "unknown"], out var rootTokens);

        Assert.NotNull(root);
        Assert.Equal("sync", root.CommandPath);
        Assert.Equal(1, rootTokens);
        Assert.Empty(registry.Errors);
    }
}

using CommandDotNet;
using DryIoc;
using SkyCD.Cli.Execution;
using SkyCD.SDK.Console;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class CliCommandRegistrationsTests
{
    [Command("root")]
    private sealed class RootStub : IConsolePluginCapability, IConsoleCommandJsonOutput
    {
        [Subcommand] public ChildStub Child { get; } = new();
        [Subcommand] public UnregisteredStub? Uninitialized { get; }

        public bool JsonOutput { get; set; }
    }

    [Command("child")]
    private sealed class ChildStub : IConsolePluginCapability, IConsoleCommandJsonOutput
    {
        public bool JsonOutput { get; set; }
    }

    [Fact]
    public void Register_ReusesExistingSubcommandAndAppliesJsonOutput()
    {
        var root = new RootStub { JsonOutput = true };
        using var container = new Container();
        CliCommandRegistrations.Register(container, new AppRunner<RootStub>(), root);

        Assert.Same(root.Child, container.Resolve<ChildStub>());
        Assert.True(root.Child.JsonOutput);
    }

    [Fact]
    public void Register_LeavesUnrelatedTypesUnregistered()
    {
        using var container = new Container();
        CliCommandRegistrations.Register(container, new AppRunner<RootStub>(), new RootStub());

        Assert.Null(container.Resolve(typeof(string), IfUnresolved.ReturnDefault));
    }

    [Fact]
    public void Register_ActivatesAnUninitializedSubcommand()
    {
        using var container = new Container();
        CliCommandRegistrations.Register(container, new AppRunner<RootStub>(), new RootStub());

        Assert.IsType<UnregisteredStub>(container.Resolve<UnregisteredStub>());
    }

    [Command("uninitialized")]
    private sealed class UnregisteredStub
    {
        public UnregisteredStub()
        {
        }
    }
}

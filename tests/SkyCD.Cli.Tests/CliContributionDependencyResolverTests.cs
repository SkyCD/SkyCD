using CommandDotNet;
using SkyCD.Cli.Execution;
using SkyCD.SDK.Console;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class CliContributionDependencyResolverTests
{
    [Command("root")]
    private sealed class RootStub : IConsolePluginCapability, IConsoleCommandJsonOutput
    {
        [Subcommand] public ChildStub Child { get; } = new();

        public bool JsonOutput { get; set; }
    }

    [Command("child")]
    private sealed class ChildStub : IConsolePluginCapability, IConsoleCommandJsonOutput
    {
        public bool JsonOutput { get; set; }
    }

    [Fact]
    public void TryResolve_ReturnsTheRegisteredSubcommandInstance()
    {
        var root = new RootStub();
        var resolver = new CliContributionDependencyResolver(root);

        var found = resolver.TryResolve(typeof(ChildStub), out var instance);

        Assert.True(found);
        Assert.Same(root.Child, instance);
    }

    [Fact]
    public void TryResolve_PropagatesJsonOutputFromRootToSubcommand()
    {
        var root = new RootStub { JsonOutput = true };
        var resolver = new CliContributionDependencyResolver(root);

        Assert.True(resolver.TryResolve(typeof(ChildStub), out _));

        Assert.True(root.Child.JsonOutput);
    }

    [Fact]
    public void TryResolve_ReturnsFalseForUnknownTypes()
    {
        var resolver = new CliContributionDependencyResolver(new RootStub());

        var found = resolver.TryResolve(typeof(string), out var instance);

        Assert.False(found);
        Assert.Null(instance);
    }

    [Fact]
    public void Resolve_FallsBackToActivationForUnknownTypes()
    {
        var resolver = new CliContributionDependencyResolver(new RootStub());

        var instance = resolver.Resolve(typeof(UnregisteredStub));

        Assert.IsType<UnregisteredStub>(instance);
    }

    private sealed class UnregisteredStub
    {
        public UnregisteredStub()
        {
        }
    }
}

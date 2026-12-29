using System.IO;
using System.Text.Json;
using CommandDotNet;
using SkyCD.Cli.Execution;
using SkyCD.SDK.Console;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Cli.Tests;

[Collection("Console capture")]
public sealed class AccountProviderDispatchTests
{
    [Fact]
    public void ResolverReusesNestedCommandAndAppliesParentJsonSetting()
    {
        var root = new ParentCommand { JsonOutput = true };
        var resolver = new CliContributionDependencyResolver(root);

        Assert.Same(root.Child, resolver.Resolve(typeof(ChildCommand)));
        Assert.True(root.Child.JsonOutput);

        root.JsonOutput = false;
        Assert.Same(root.Child, resolver.Resolve(typeof(ChildCommand)));
        Assert.False(root.Child.JsonOutput);
    }

    private sealed class ParentCommand : IConsoleCommandJsonOutput
    {
        public bool JsonOutput { get; set; }
        [Subcommand] public ChildCommand Child { get; } = new("plugin dependency");
    }

    private sealed class ChildCommand(string dependency) : IConsoleCommandJsonOutput
    {
        public string Dependency { get; } = dependency;
        public bool JsonOutput { get; set; }
    }
}

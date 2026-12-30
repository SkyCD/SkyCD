using CommandDotNet;
using DryIoc;
using SkyCD.SDK.Console;
using Xunit;

namespace SkyCD.Cli.Tests;

[Collection("Console capture")]
public sealed class AccountProviderDispatchTests
{
    [Fact]
    public void ResolverReusesNestedCommandAndAppliesParentJsonSetting()
    {
        var root = new ParentCommand { JsonOutput = true };
        using var container = new Container();
        var runner = CliHost.CreateContributionRunner(root, container);

        Assert.Equal(0, runner.Run("child", "record"));
        Assert.True(root.Child.ObservedJsonOutput);

        root.JsonOutput = false;
        Assert.Equal(0, runner.Run("child", "record"));
        Assert.False(root.Child.ObservedJsonOutput);
        Assert.Equal(2, root.Child.CallCount);
    }

    private sealed class ParentCommand : IConsoleCommandJsonOutput
    {
        public bool JsonOutput { get; set; }
        [Subcommand] public ChildCommand Child { get; } = new("plugin dependency");
    }

    [Command("child")]
    private sealed class ChildCommand(string dependency) : IConsoleCommandJsonOutput
    {
        public bool JsonOutput { get; set; }
        public bool ObservedJsonOutput { get; private set; }
        public int CallCount { get; private set; }

        [Command("record")]
        public void Record()
        {
            Assert.Equal("plugin dependency", dependency);
            ObservedJsonOutput = JsonOutput;
            CallCount++;
        }
    }
}

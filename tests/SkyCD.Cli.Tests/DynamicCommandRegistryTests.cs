using CommandDotNet;
using SkyCD.Extensions.CommandDotNet;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class DynamicCommandRegistryTests
{
    [Fact]
    public void ResolveCommand_UsesLongestPathAndReportsCaseInsensitiveCollisions()
    {
        var root = new RootCommand();
        var conflictingRoot = new RootCommand();
        var registry = new DynamicCommandRegistry<object>();
        registry.Register([root, root.Child, conflictingRoot, conflictingRoot.Child],
            command => ReferenceEquals(command, root) || ReferenceEquals(command, root.Child) ? "first" : "second");

        var resolved = registry.ResolveCommand(["ROOT", "Child", "--option"], out var consumed);

        Assert.Equal(2, consumed);
        Assert.Same(root.Child, resolved?.CommandInstance);
        Assert.Equal(new CommandCollision("root child", "first", "second"),
            Assert.Single(registry.GetCollisions("ROOT CHILD")));
    }

    [Command("root")]
    private sealed class RootCommand
    {
        [Subcommand]
        public ChildCommand Child { get; } = new();
    }

    [Command("child")]
    private sealed class ChildCommand;
}

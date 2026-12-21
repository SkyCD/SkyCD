using System.IO;
using System.Text.Json;
using CommandDotNet;
using SkyCD.Cli.Execution;
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.Feature.LicenseInventory;
#endif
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

#if MARKETPLACE_CONFORMANCE
    [Theory]
    [InlineData("licenses", "licenses")]
    [InlineData("subscriptions", "subscriptions")]
    public void ListCommand_GlobalJsonFlagProducesEmptyJsonArray(string subcommand, string recordCollection)
    {
        using var workspace = new TestWorkspace();
        var translations = new TestTranslationRegistry();
        var rootCommand = new AccountsListCommand(translations);
        using var registry = new CliContributionRegistry();
        registry.Register([rootCommand, new LicensesListCommand(translations), new SubscriptionsListCommand(translations)]);

        var contribution = registry.ResolveCommand(["list", subcommand], out var consumedTokens);
        Assert.Equal(1, consumedTokens);
        Assert.NotNull(contribution);
        Assert.Same(rootCommand, contribution.CommandInstance);

        CliHost.ApplyJsonOutput(contribution.CommandInstance, jsonOutput: true);
        var runner = CliHost.CreateContributionRunner(contribution.CommandInstance);
        var previousOut = System.Console.Out;
        using var output = new StringWriter();

        try
        {
            System.Console.SetOut(output);
            var exitCode = runner.Run([subcommand, "--store", workspace.GetPath("accounts.json")]);
            Assert.Equal(0, exitCode);
        }
        finally
        {
            System.Console.SetOut(previousOut);
        }

        using var document = JsonDocument.Parse(output.ToString());
        var records = document.RootElement.GetProperty(recordCollection);
        Assert.Equal(JsonValueKind.Array, records.ValueKind);
        Assert.Equal(0, records.GetArrayLength());
    }
#endif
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

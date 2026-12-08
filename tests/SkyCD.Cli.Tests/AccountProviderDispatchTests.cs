using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using CommandDotNet;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.SDK.Capabilities.Cli;
using SkyCD.Plugin.Feature.LicenseInventory;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Cli.Tests;

[Collection("Console capture")]
public sealed class AccountProviderDispatchTests
{
    [Fact]
    public void RunnerUsesConfiguredInstanceWithAccountProvidersAndJsonOutput()
    {
        var command = new AccountCommand();
        CliHost.ApplyAccountProviders([command], [new IndependentProvider()]);
        CliHost.ApplyJsonOutput(command, true);
        using var registry = new CliContributionRegistry();
        registry.Register([command]);
        var contribution = registry.ResolveCommand(["sync", "independent"], out var consumed);
        Assert.Equal(1, consumed);
        Assert.NotNull(contribution);
        Assert.Equal(0, CliHost.CreateContributionRunner(contribution.CommandInstance).Run(["independent"]));
        Assert.True(command.Executed);
    }

    [Theory]
    [InlineData("licenses", "licenses")]
    [InlineData("subscriptions", "subscriptions")]
    public void ListCommand_GlobalJsonFlagProducesEmptyJsonArray(string subcommand, string recordCollection)
    {
        using var workspace = new TestWorkspace();
        var rootCommand = new AccountsListCommand();
        using var registry = new CliContributionRegistry();
        registry.Register([rootCommand, new LicensesListCommand(), new SubscriptionsListCommand()]);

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

    [Command("sync")]
    public sealed class AccountCommand : ICliPluginCapability, IAccountSyncProviderConsumer, ISupportsJsonOutput
    {
        public IReadOnlyList<IAccountSyncProvider> Providers { get; set; } = [];
        public bool JsonOutput { get; set; }
        public bool Executed { get; private set; }

        [DefaultCommand]
        public int Execute(string providerId)
        {
            Executed = true;
            Assert.True(JsonOutput);
            Assert.Equal(providerId, Assert.Single(Providers).ProviderId);
            return 0;
        }
    }

    public sealed class IndependentProvider : IAccountSyncProvider
    {
        public string ProviderId => "independent";
        public string DisplayName => "Independent";
        public IReadOnlyList<LicenseRecord> NormalizeLicenses(IEnumerable<ImportedAccountRow> rows) => [];
        public IReadOnlyList<SubscriptionRecord> NormalizeSubscriptions(IEnumerable<ImportedAccountRow> rows) => [];
    }
}

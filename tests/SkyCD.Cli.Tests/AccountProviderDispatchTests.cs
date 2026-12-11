using System.IO;
using System.Text.Json;
using SkyCD.Plugin.Feature.LicenseInventory;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Cli.Tests;

[Collection("Console capture")]
public sealed class AccountProviderDispatchTests
{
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
}

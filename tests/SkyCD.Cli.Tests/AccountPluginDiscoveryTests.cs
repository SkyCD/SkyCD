using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.LicenseInventory;
using SkyCD.Plugin.Feature.LicenseInventory.Models;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Cli.Tests;

[Collection("Console capture")]
public sealed class AccountPluginDiscoveryTests
{
    [Fact]
    public async Task DiscoversInventoryCommandAndImportsWithJsonOutput()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(AccountsSyncCommand).Assembly);
        var command = Assert.Single(plugin.Capabilities.OfType<AccountsSyncCommand>());
        CliHost.ApplyJsonOutput(command, true);
        using var workspace = new TestWorkspace();
        var directory = workspace.Root;
        var previousOut = System.Console.Out;
        using var output = new StringWriter();
        try
        {
            System.Console.SetOut(output);
            var import = Path.Combine(directory, "import.json");
            await File.WriteAllTextAsync(import, """[{"product":"Independent Tool"}]""");
            var store = Path.Combine(directory, "accounts.json");
            var exitCode = await CliHost.CreateContributionRunner(command)
                .RunAsync(["THIRDPARTY", "--from", import, "--store", store]);
            Assert.Equal(0, exitCode);
            Assert.Contains("\"provider\": \"THIRDPARTY\"", output.ToString(), StringComparison.Ordinal);
            Assert.Equal("Independent Tool", Assert.Single(new AccountStore(store).Load().Licenses).Product);
        }
        finally
        {
            System.Console.SetOut(previousOut);
        }
    }
}

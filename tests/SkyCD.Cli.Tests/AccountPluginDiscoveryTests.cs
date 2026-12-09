using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommandDotNet;
using CommandDotNet.Builders;
using SkyCD.Plugin.Feature.LicenseInventory;
using SkyCD.Plugin.Feature.LicenseInventory.Models;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class AccountPluginDiscoveryTests
{
    [Fact]
    public async Task ThirdPartyProviderDispatchesThroughGenericCommandWithJsonOutput()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(ThirdPartyAccountProvider).Assembly);
        var command = new AccountsSyncCommand
        {
            JsonOutput = true,
            Providers = plugin.Capabilities.OfType<IAccountSyncProvider>().ToArray()
        };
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
            var exitCode = await new AppRunner<AccountsSyncCommand>()
                .UseDependencyResolver(new AccountCommandResolver(command))
                .RunAsync(["THIRDPARTY", "--from", import, "--store", store]);
            Assert.Equal(0, exitCode);
            Assert.Contains("\"provider\": \"thirdparty\"", output.ToString(), StringComparison.Ordinal);
            Assert.Equal("Independent Tool", Assert.Single(new AccountStore(store).Load().Licenses).Product);
        }
        finally
        {
            System.Console.SetOut(previousOut);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrAmbiguousProviderDoesNotModifyStore(bool duplicate)
    {
        using var workspace = new TestWorkspace();
        var directory = workspace.Root;
        var path = Path.Combine(directory, "accounts.json");
        await File.WriteAllTextAsync(path, "existing data");
        var command = new AccountsSyncCommand
        {
            Providers = duplicate ? [new ThirdPartyAccountProvider(), new ThirdPartyAccountProvider()] : []
        };
        var previousError = System.Console.Error;
        using var error = new StringWriter();
        try
        {
            System.Console.SetError(error);
            Assert.Equal(2, await command.Execute("thirdparty", storePath: path));
            Assert.Equal("existing data", await File.ReadAllTextAsync(path));
            Assert.Contains(duplicate ? "Multiple" : "not installed", error.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            System.Console.SetError(previousError);
        }
    }
}

public sealed class ThirdPartyAccountProvider : IAccountSyncProvider
{
    public string ProviderId => "thirdparty";
    public string DisplayName => "Third party";

    public IReadOnlyList<LicenseRecord> NormalizeLicenses(IEnumerable<ImportedAccountRow> rows) =>
        rows.Select(row => new LicenseRecord
        {
            Id = "thirdparty:" + row.Product,
            Provider = ProviderId,
            Product = row.Product!
        }).ToArray();

    public IReadOnlyList<SubscriptionRecord> NormalizeSubscriptions(IEnumerable<ImportedAccountRow> rows) => [];
}

internal sealed class AccountCommandResolver(AccountsSyncCommand command) : IDependencyResolver
{
    public object Resolve(Type type) => command;
    public bool TryResolve(Type type, out object instance)
    {
        instance = command;
        return type == typeof(AccountsSyncCommand);
    }
}

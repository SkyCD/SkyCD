using SkyCD.SDK.Capabilities.Accounts;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.Plugin.Feature.LicenseInventory.Models;

namespace SkyCD.Plugin.Feature.LicenseInventory.Tests;

[Collection("Console capture")]
public sealed class AccountsCommandTests : IDisposable
{
    private readonly TestWorkspace workspace = new();

    public void Dispose()
    {
        workspace.Dispose();
    }

    [Fact]
    public async Task Sync_WithImportFile_PersistsNormalizedRecords()
    {
        var directory = workspace.Root;
        var storePath = Path.Combine(directory, "accounts.json");
        var importPath = Path.Combine(directory, "licenses.json");
        await File.WriteAllTextAsync(importPath, """
            [
              { "product": "IntelliJ IDEA Ultimate", "seats": 2, "expiresUtc": "2030-01-01T00:00:00Z" },
              { "product": "Custom Tool", "seats": 1 }
            ]
            """);

        var (exitCode, output) = await RunAsync(() =>
            new AccountsSyncCommand { Providers = [new LicenseProvider()] }.Execute("testlicenses", fromFile: importPath, storePath: storePath));

        Assert.Equal(0, exitCode);
        Assert.Contains("2 added", output, StringComparison.Ordinal);

        var data = new AccountStore(storePath).Load();
        Assert.Equal(2, data.Licenses.Count);
        Assert.Contains(data.Licenses, l => l.Product == "IntelliJ IDEA Ultimate" && l.Seats == 2);
        Assert.True(data.LastSyncedUtcByProvider.ContainsKey("testlicenses"));
    }

    [Fact]
    public async Task Sync_WithJsonOutput_EmitsStructuredSummary()
    {
        var directory = workspace.Root;
        var storePath = Path.Combine(directory, "accounts.json");
        var command = new AccountsSyncCommand { JsonOutput = true, Providers = [new LicenseProvider()] };

        var (exitCode, output) = await RunAsync(() => command.Execute("testlicenses", storePath: storePath));

        Assert.Equal(0, exitCode);
        using var document = JsonDocument.Parse(output);
        Assert.Equal("testlicenses", document.RootElement.GetProperty("provider").GetString());
        Assert.Equal(0, document.RootElement.GetProperty("added").GetInt32());
    }

    [Fact]
    public async Task Sync_MissingImportFile_ReturnsInvalidArguments()
    {
        var (exitCode, _) = await RunAsync(() => new AccountsSyncCommand { Providers = [new LicenseProvider()] }.Execute("testlicenses",
            fromFile: Path.Combine(workspace.Root, "missing.json"),
            storePath: Path.Combine(workspace.Root, "accounts.json")));
        Assert.Equal(2, exitCode);
    }

    [Fact]
    public async Task Sync_InvalidImportFile_ReturnsInvalidArguments()
    {
        var directory = workspace.Root;
        var importPath = Path.Combine(directory, "bad.json");
        await File.WriteAllTextAsync(importPath, """[{ "seats": 1 }]""");

        var (exitCode, _) = await RunAsync(() => new AccountsSyncCommand { Providers = [new LicenseProvider()] }.Execute("testlicenses",
            fromFile: importPath,
            storePath: Path.Combine(directory, "accounts.json")));
        Assert.Equal(2, exitCode);
    }

    [Fact]
    public async Task List_EmptyStore_ReportsNoRecords()
    {
        var (licenseCode, licenseOutput) = await RunAsync(() =>
            new LicensesListCommand().Execute(storePath: TempStorePath()));
        Assert.Equal(0, licenseCode);
        Assert.Contains("No licenses recorded.", licenseOutput, StringComparison.Ordinal);

        var (subscriptionCode, subscriptionOutput) = await RunAsync(() =>
            new SubscriptionsListCommand().Execute(storePath: TempStorePath()));
        Assert.Equal(0, subscriptionCode);
        Assert.Contains("No subscriptions recorded.", subscriptionOutput, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_WithRecords_PrintsTableAndJson()
    {
        var storePath = await SeedStoreAsync();

        var (tableCode, tableOutput) = await RunAsync(() =>
            new LicensesListCommand().Execute(storePath: storePath));
        Assert.Equal(0, tableCode);
        Assert.Contains("IntelliJ IDEA Ultimate", tableOutput, StringComparison.Ordinal);

        var jsonCommand = new SubscriptionsListCommand { JsonOutput = true };
        var (jsonCode, jsonOutput) = await RunAsync(() => jsonCommand.Execute(storePath: storePath));
        Assert.Equal(0, jsonCode);
        using var document = JsonDocument.Parse(jsonOutput);
        Assert.Equal("Microsoft 365 E5", document.RootElement.GetProperty("subscriptions")[0].GetProperty("product").GetString());
        Assert.Equal("active", document.RootElement.GetProperty("subscriptions")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Export_WritesStdoutAndFile()
    {
        var storePath = await SeedStoreAsync();

        var (stdoutCode, stdoutOutput) = await RunAsync(() =>
            new InventoryExportCommand().Execute(storePath: storePath));
        Assert.Equal(0, stdoutCode);
        using (var document = JsonDocument.Parse(stdoutOutput))
        {
            Assert.Equal(1, document.RootElement.GetProperty("version").GetInt32());
            Assert.Single(document.RootElement.GetProperty("licenses").EnumerateArray());
        }

        var outFile = Path.Combine(workspace.Root, "inventory.json");
        var (fileCode, fileOutput) = await RunAsync(() =>
            new InventoryExportCommand().Execute(storePath: storePath, outFile: outFile));
        Assert.Equal(0, fileCode);
        Assert.Contains("Wrote inventory to", fileOutput, StringComparison.Ordinal);
        Assert.True(File.Exists(outFile));
    }

    private async Task<string> SeedStoreAsync()
    {
        var directory = workspace.Root;
        var storePath = Path.Combine(directory, "accounts.json");
        var importPath = Path.Combine(directory, "seed.json");
        await File.WriteAllTextAsync(importPath, """
            [{ "product": "IntelliJ IDEA Ultimate", "seats": 1, "expiresUtc": "2030-01-01T00:00:00Z" }]
            """);
        await new AccountsSyncCommand { Providers = [new LicenseProvider()] }.Execute("testlicenses", fromFile: importPath, storePath: storePath);
        await File.WriteAllTextAsync(importPath, """
            [{ "product": "Microsoft 365 E5", "seats": 5, "renewsUtc": "2030-06-01T00:00:00Z" }]
            """);
        await new AccountsSyncCommand { Providers = [new SubscriptionProvider()] }.Execute("testsubscriptions", fromFile: importPath, storePath: storePath);
        return storePath;
    }

    private string TempStorePath() => Path.Combine(workspace.Root, "accounts.json");

    private static async Task<(int ExitCode, string Output)> RunAsync(Func<Task<int>> invoke)
    {
        var previousOut = Console.Out;
        var previousError = Console.Error;
        var output = new StringWriter();
        var error = new StringWriter();
        Console.SetOut(output);
        Console.SetError(error);
        try
        {
            var exitCode = await invoke();
            return (exitCode, output.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }

    private sealed class LicenseProvider : IAccountSyncProvider
    {
        internal LicenseProvider()
        {
        }

        public string ProviderId => "testlicenses";
        public string DisplayName => "Test licenses";

        public IReadOnlyList<LicenseRecord> NormalizeLicenses(IEnumerable<ImportedAccountRow> rows) =>
            (rows ?? []).Select(row => new LicenseRecord
            {
                Id = AccountNormalization.BuildId(ProviderId, "license", row.Product ?? string.Empty),
                Provider = ProviderId,
                Product = row.Product!,
                Seats = Math.Max(0, row.Seats),
                ExpiresUtc = row.ExpiresUtc,
                Notes = string.IsNullOrWhiteSpace(row.Notes) ? null : row.Notes.Trim()
            }).ToList();

        public IReadOnlyList<SubscriptionRecord> NormalizeSubscriptions(IEnumerable<ImportedAccountRow> rows) => [];
    }

    private sealed class SubscriptionProvider : IAccountSyncProvider
    {
        internal SubscriptionProvider()
        {
        }

        public string ProviderId => "testsubscriptions";
        public string DisplayName => "Test subscriptions";

        public IReadOnlyList<LicenseRecord> NormalizeLicenses(IEnumerable<ImportedAccountRow> rows) => [];

        public IReadOnlyList<SubscriptionRecord> NormalizeSubscriptions(IEnumerable<ImportedAccountRow> rows) =>
            (rows ?? []).Select(row => new SubscriptionRecord
            {
                Id = AccountNormalization.BuildId(ProviderId, "subscription", row.Product ?? string.Empty),
                Provider = ProviderId,
                Product = row.Product!,
                Seats = Math.Max(0, row.Seats),
                RenewsUtc = row.RenewsUtc,
                Notes = string.IsNullOrWhiteSpace(row.Notes) ? null : row.Notes.Trim()
            }).ToList();
    }
}

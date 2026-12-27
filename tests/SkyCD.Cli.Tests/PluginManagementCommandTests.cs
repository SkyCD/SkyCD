using SkyCD.Plugin.Runtime.Hosting;
using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Cli.Console.Plugins;
using SkyCD.Cli.Enum;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class PluginManagementCommandTests : IDisposable
{
    private const string PackageId = "SkyCD.Plugin.Feature.Fixture";
    private const string PluginId = "fixture.plugin";
    private static readonly Uri Feed = new("https://publisher.example/v3/index.json");
    private readonly TestWorkspace workspace = new();
    private readonly DatabaseManager database = new();
    private readonly StringWriter stdout = new();
    private readonly StringWriter stderr = new();
    private readonly PackageOperations operations = new();
    private readonly PluginManager manager;
    private readonly CliHost host;
    private PluginCatalogSnapshot catalog;
    private int catalogFetches;

    public PluginManagementCommandTests()
    {
        database.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(database);
        manager = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options),
            new DiscoveredPluginFactory(), repositories.For<PluginDocument>());
        catalog = Catalog(Release("2.0.0", Feed));
        host = new CliHost(stdout, stderr, manager)
        {
            CreatePluginManagementOverride = () =>
            {
                var index = new CliMarketplaceCatalog(workspace.GetPath("marketplace-index.json"), "fixture",
                    _ =>
                    {
                        catalogFetches++;
                        return Task.FromResult(catalog);
                    });
                return new CliPluginManagement(index.LoadAsync, operations, operations, operations, manager);
            }
        };
    }

    [Fact]
    public async Task SearchListsUninstalledPackagesAndFiltersByName()
    {
        var result = await host.TryRunAsync(["plugins", "search", "fixture", "--json"]);

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        using var output = JsonDocument.Parse(stdout.ToString());
        var package = Assert.Single(output.RootElement.GetProperty("packages").EnumerateArray());
        Assert.Equal(PackageId, package.GetProperty("PackageId").GetString());
        Assert.Equal("2.0.0", package.GetProperty("Version").GetString());
        Assert.Empty(operations.States);
    }

    [Fact]
    public async Task SearchReportsOfflineFailure()
    {
        catalog = catalog with
        {
            CatalogStatus = PluginCatalogStatus.Offline,
            CatalogDetail = PluginSourceStatusDetail.ForCatalog(PluginCatalogStatus.Offline),
            Packages = [],
            BestReleases = []
        };

        Assert.Equal(CliExitCodes.CommandFailed, (await host.TryRunAsync(["plugins", "search"])).ExitCode);
        Assert.Contains("could not be reached", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpdateRefreshesTheSavedIndexWithoutUpgradingInstalledPlugins()
    {
        operations.States.Add(PluginId, Installed("1.0.0"));
        Assert.Equal(CliExitCodes.Success, (await host.TryRunAsync(["plugins", "search"])).ExitCode);
        Assert.Equal(1, catalogFetches);

        catalog = Catalog(Release("3.0.0", Feed));
        Assert.Equal(CliExitCodes.Success, (await host.TryRunAsync(["plugins", "update", "--json"])).ExitCode);
        Assert.Equal(2, catalogFetches);
        Assert.Empty(operations.Requests);

        stdout.GetStringBuilder().Clear();
        Assert.Equal(CliExitCodes.Success, (await host.TryRunAsync(["plugins", "search", "--json"])).ExitCode);
        using var output = JsonDocument.Parse(stdout.ToString());
        var package = Assert.Single(output.RootElement.GetProperty("packages").EnumerateArray());
        Assert.Equal("3.0.0", package.GetProperty("Version").GetString());
        Assert.Equal(2, catalogFetches);

        Assert.Equal(CliExitCodes.Success, (await host.TryRunAsync(["plugins", "upgrade"])).ExitCode);
        Assert.Equal("3.0.0", Assert.Single(operations.Requests).version);
        Assert.Equal(2, catalogFetches);
    }

    [Fact]
    public async Task UpdateKeepsTheSavedIndexWhenTheRefreshFails()
    {
        Assert.Equal(CliExitCodes.Success, (await host.TryRunAsync(["plugins", "update"])).ExitCode);
        catalog = catalog with
        {
            CatalogStatus = PluginCatalogStatus.Offline,
            CatalogDetail = PluginSourceStatusDetail.ForCatalog(PluginCatalogStatus.Offline),
            Packages = [],
            BestReleases = []
        };

        Assert.Equal(CliExitCodes.CommandFailed, (await host.TryRunAsync(["plugins", "update"])).ExitCode);
        Assert.Contains("could not be reached", stderr.ToString(), StringComparison.Ordinal);

        stdout.GetStringBuilder().Clear();
        Assert.Equal(CliExitCodes.Success, (await host.TryRunAsync(["plugins", "search"])).ExitCode);
        Assert.Contains(PackageId, stdout.ToString(), StringComparison.Ordinal);
        Assert.Equal(2, catalogFetches);
    }

    [Fact]
    public async Task UpdateRejectsPackageOperands()
    {
        Assert.Equal(CliExitCodes.InvalidArguments, (await host.TryRunAsync(["plugins", "update", PackageId])).ExitCode);
        Assert.Equal(0, catalogFetches);
    }

    [Fact]
    public async Task InstallStagesTheSelectedReleaseAndReportsRestart()
    {
        var result = await host.TryRunAsync(["plugins", "install", PackageId.ToLowerInvariant(), "--json"]);

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.Equal(new PluginPackageRequest(Feed.AbsoluteUri, PackageId, "2.0.0"), Assert.Single(operations.Requests));
        using var output = JsonDocument.Parse(stdout.ToString());
        var change = Assert.Single(output.RootElement.GetProperty("changes").EnumerateArray());
        Assert.True(change.GetProperty("RestartRequired").GetBoolean());
    }

    [Fact]
    public async Task InstallRejectsUnknownPackages()
    {
        Assert.Equal(CliExitCodes.CommandFailed, (await host.TryRunAsync(["plugins", "install", "missing"])).ExitCode);
        Assert.Empty(operations.Requests);
    }

    [Fact]
    public async Task UninstallResolvesPackageIdToInstalledPluginId()
    {
        operations.States.Add(PluginId, Installed("1.0.0"));

        Assert.Equal(CliExitCodes.Success, (await host.TryRunAsync(["plugins", "uninstall", PackageId])).ExitCode);
        Assert.Equal(PluginId, Assert.Single(operations.Uninstalled));
        Assert.Empty(operations.States);
    }

    [Fact]
    public async Task UninstallCancelsAnInstallThatHasNotActivated()
    {
        operations.States.Add(PluginId, Installed(null) with
        {
            Status = PluginInstallOperationStatus.PendingRestart,
            PendingVersion = "1.0.0",
            IsFreshInstall = true
        });

        Assert.Equal(CliExitCodes.Success, (await host.TryRunAsync(["plugins", "uninstall", PluginId])).ExitCode);
        Assert.Equal(PluginId, Assert.Single(operations.Cancelled));
        Assert.Empty(operations.Uninstalled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpgradeSelectsNewerVersionFromInstalledFeed(bool upgradeAll)
    {
        operations.States.Add(PluginId, Installed("1.0.0"));
        catalog = Catalog(Release("9.0.0", new Uri("https://other.example/v3/index.json")), Release("2.0.0", Feed));
        var args = upgradeAll ? new[] { "plugins", "upgrade" } : ["plugins", "upgrade", PluginId];

        Assert.Equal(CliExitCodes.Success, (await host.TryRunAsync(args)).ExitCode);
        Assert.Equal(new PluginPackageRequest(Feed.AbsoluteUri, PackageId, "2.0.0"), Assert.Single(operations.Requests));
    }

    [Fact]
    public async Task UpgradeDoesNotDowngrade()
    {
        operations.States.Add(PluginId, Installed("3.0.0"));

        Assert.Equal(CliExitCodes.Success, (await host.TryRunAsync(["plugins", "upgrade", PackageId])).ExitCode);
        Assert.Empty(operations.Requests);
        Assert.Contains("up to date", stdout.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("enable", false, true)]
    [InlineData("disable", true, false)]
    public async Task EnableAndDisablePersistTheExplicitPreference(string command, bool initiallyEnabled, bool expected)
    {
        manager.SavePluginEnabledStates([(PluginId, initiallyEnabled)]);
        manager.ApplyDiscovery(new PluginDiscovery([new DiscoveredPlugin
        {
            Id = PluginId,
            Name = "Fixture",
            Version = new Version(1, 0),
            MinHostVersion = new NuGetVersion(3, 0, 0),
            FileName = "Fixture.dll",
            Capabilities = []
        }], []));

        var result = await host.TryRunAsync(["plugins", command, PluginId.ToUpperInvariant()]);

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var descriptor = Assert.Single(manager.GetPluginDescriptors());
        Assert.Equal(expected, descriptor.IsEnabled);
        Assert.True(descriptor.IsEnabledExplicitlySet);
    }

    [Theory]
    [InlineData("enable")]
    [InlineData("disable")]
    [InlineData("uninstall")]
    [InlineData("upgrade")]
    public async Task CommandsRejectUnknownInstalledPlugins(string command)
    {
        Assert.Equal(CliExitCodes.CommandFailed, (await host.TryRunAsync(["plugins", command, "missing"])).ExitCode);
        Assert.Empty(manager.GetPluginDescriptors());
    }

    private static MarketplaceRelease Release(string version, Uri feed) => new()
    {
        PackageId = PackageId,
        Version = PluginPackageVersion.Parse(version),
        SourceUri = new Uri(feed, "/marketplace.json"),
        FeedUri = feed,
        MinHostVersion = new NuGetVersion(3, 0, 0),
        Compatibility = PluginCompatibilityReport.Eligible()
    };

    private static PluginCatalogSnapshot Catalog(params MarketplaceRelease[] releases) => new()
    {
        ResolvedAt = DateTimeOffset.UtcNow,
        CatalogStatus = PluginCatalogStatus.Loaded,
        CatalogDetail = PluginSourceStatusDetail.ForCatalog(PluginCatalogStatus.Loaded),
        Packages = releases.Select(release => new MarketplacePackage
        {
            PackageId = PackageId,
            DisplayName = "Fixture",
            SourceUri = release.SourceUri,
            FeedUri = release.FeedUri,
            Releases = [release],
            BestRelease = release
        }).ToArray(),
        BestReleases = releases
    };

    private static PluginInstallState Installed(string? version) => new()
    {
        PluginId = PluginId,
        PackageId = PackageId,
        SourceUrl = Feed.AbsoluteUri,
        Status = PluginInstallOperationStatus.Installed,
        ActiveVersion = version
    };

    public void Dispose()
    {
        stdout.Dispose();
        stderr.Dispose();
        database.Dispose();
        workspace.Dispose();
    }

    private sealed class PackageOperations : IPluginPackageInstaller, IPluginInstallStateSource, IPluginPackageUninstaller
    {
        public Dictionary<string, PluginInstallState> States { get; } = new();
        public List<PluginPackageRequest> Requests { get; } = [];
        public List<string> Uninstalled { get; } = [];
        public List<string> Cancelled { get; } = [];

        public IReadOnlyDictionary<string, PluginInstallState> GetInstallStates() => States;

        public PluginInstallState GetInstallState(string pluginId) =>
            States.GetValueOrDefault(pluginId) ?? PluginInstallState.NotInstalled(pluginId);

        public Task<PluginInstallResult> StageInstallAsync(PluginPackageRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(PluginInstallResult.Success(Installed(null) with
            {
                Status = PluginInstallOperationStatus.PendingRestart,
                PendingVersion = request.version
            }));
        }

        public Task<IReadOnlyList<PluginInstallResult>> ApplyPendingAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PluginInstallResult>>([]);

        public Task<PluginInstallResult> CancelPendingAsync(string pluginId, CancellationToken cancellationToken)
        {
            Cancelled.Add(pluginId);
            States.Remove(pluginId);
            return Task.FromResult(PluginInstallResult.Success(PluginInstallState.NotInstalled(pluginId)));
        }

        public Task<PluginInstallResult> UninstallAsync(string pluginId, CancellationToken cancellationToken)
        {
            Uninstalled.Add(pluginId);
            States.Remove(pluginId);
            return Task.FromResult(PluginInstallResult.Success(PluginInstallState.NotInstalled(pluginId)));
        }
    }
}

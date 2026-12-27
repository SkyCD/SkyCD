using NuGet.Versioning;
using System;
using System.Linq;
using SkyCD.Plugin.Runtime.Marketplace;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Services;
using Xunit;

namespace SkyCD.Core.Tests.Marketplace;

/// <summary>The shipped catalog address and the recognition rule that keeps it out of the repository list.</summary>
public sealed class PluginCatalogOptionsTests
{
    private static PluginCatalogOptions Options() => PluginCatalogDefaults.CreateOptions(new NuGetVersion(3, 5, 0));

    [Fact]
    public void DefaultCatalogEndpoint_IsTheGitHubPagesCatalog()
    {
        Assert.Equal("https://skycd.github.io/awesome-skycd/plugins.json",
            PluginCatalogDefaults.DefaultCatalogEndpoint.AbsoluteUri);
        Assert.DoesNotContain("raw.githubusercontent.com", PluginCatalogDefaults.DefaultCatalogEndpoint.AbsoluteUri,
            StringComparison.OrdinalIgnoreCase);
        var options = Options();
        Assert.Equal(PluginCatalogDefaults.DefaultCatalogEndpoint, Assert.Single(options.CatalogEndpoints));
        Assert.Equal(new NuGetVersion(3, 5, 0), options.HostVersion);
    }

    [Fact]
    public void RetiredCatalogEndpoint_IsRecognizedAsBuiltIn()
    {
        Assert.True(PluginCatalogDefaults.IsBuiltInCatalogEndpoint(PluginCatalogDefaults.DefaultCatalogEndpoint));
        Assert.True(PluginCatalogDefaults.IsBuiltInCatalogEndpoint(PluginCatalogDefaults.RetiredCatalogEndpoint));
    }

    [Theory]
    [InlineData("HTTPS://SkyCD.github.io/awesome-skycd/plugins.json")]
    [InlineData("https://raw.githubusercontent.com/skycd/awesome-skycd/main/plugins.json")]
    public void IsBuiltInCatalogEndpoint_IgnoresCase(string url)
    {
        Assert.True(PluginCatalogDefaults.IsBuiltInCatalogEndpoint(new Uri(url)));
    }

    [Theory]
    [InlineData("https://repo.example/plugins.json")]
    [InlineData("https://skycd.github.io/awesome-skycd/other.json")]
    [InlineData("https://raw.githubusercontent.com/SkyCD/awesome-skycd/main/manifest.json")]
    public void IsBuiltInCatalogEndpoint_AcceptsPublisherManifests(string url)
    {
        Assert.False(PluginCatalogDefaults.IsBuiltInCatalogEndpoint(new Uri(url)));
    }

    [Fact]
    public void RepositoryStore_DropsBuiltInCatalogAddressesAndKeepsUserEntries()
    {
        var store = new PluginRepositorySourceStore(Options());

        Assert.True(store.SetSources([
            PluginCatalogDefaults.RetiredCatalogEndpoint,
            PluginCatalogDefaults.DefaultCatalogEndpoint,
            new Uri("https://repo.example/plugins.json")
        ]));

        Assert.Equal(["https://repo.example/plugins.json"],
            store.Sources.Select(static source => source.AbsoluteUri));
    }
}

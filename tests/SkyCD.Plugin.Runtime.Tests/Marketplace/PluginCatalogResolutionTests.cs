using System.Linq;
using System.Threading.Tasks;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests.Marketplace;

/// <summary>Host-specific catalog metadata rules remain verified through the package catalog.</summary>
public sealed class PluginCatalogResolutionTests
{
    [Theory]
    [InlineData("0.1.3", "3.0.0", true)]
    [InlineData("0.1.4", "3.0.0", true)]
    [InlineData("0.1.5", "3.0.0", true)]
    [InlineData("0.1.4", "4.0.0", false)]
    public async Task LegacyMetadataVersionsFollowCatalogMetadataRules(string version, string minHost, bool eligible)
    {
        const string packageId = "SkyCD.Plugin.Metadata.Xmp";
        var (catalog, feed) = PluginCatalogFixture.Create();
        using var _ = catalog;
        feed.Serve(PluginCatalogFixture.CatalogUrl, PluginCatalogFixture.Catalog(PluginCatalogFixture.SourceAUri));
        feed.ServeNuGetFeed(PluginCatalogFixture.FeedA, PluginCatalogFixture.FeedABase, (packageId, [version]));
        feed.Serve(PluginCatalogFixture.SourceAUri, PluginCatalogFixture.Manifest(PluginCatalogFixture.FeedA,
            PluginCatalogFixture.Package(packageId, PluginCatalogFixture.Release(version, minHost))));

        var package = Assert.Single((await catalog.GetCatalogAsync()).Snapshot.Packages);
        var release = Assert.Single(package.Releases);
        Assert.Equal(eligible, release.IsEligible);
        Assert.Equal(eligible, package.BestRelease is not null);
        Assert.Equal(eligible ? PluginReleaseIncompatibility.None : PluginReleaseIncompatibility.HostTooOld,
            release.Compatibility.Reason);
    }
}

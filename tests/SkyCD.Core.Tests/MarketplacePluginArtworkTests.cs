using NuGet.Versioning;
using System;
using SkyCD.Plugin.Runtime.Marketplace;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;
using Xunit;

namespace SkyCD.Core.Tests;

public sealed class MarketplacePluginArtworkTests
{
    private static readonly Func<MarketplacePackage, Uri?> Fallback =
        PluginCatalogDefaults.CreateOptions(new NuGetVersion(3, 0, 0)).FallbackArtworkResolver!;

    [Fact]
    public void FallbackArtworkResolver_ResolvesThePublishedRepositoryIcon()
    {
        var package = new MarketplacePackage
        {
            SourceUri = new Uri("https://skycd.github.io/SkyCD.Plugin.Sample.Config/plugins.json"),
            PackageId = "SkyCD.Plugin.Sample.Config"
        };

        Assert.Equal(
            "https://raw.githubusercontent.com/SkyCD/SkyCD.Plugin.Sample.Config/main/src/SkyCD.Plugin.Sample.Config/Assets/icon.ico",
            Fallback(package)?.AbsoluteUri);
    }

    [Theory]
    [InlineData("https://example.com/SkyCD.Plugin.Sample.Config/plugins.json", "SkyCD.Plugin.Sample.Config")]
    [InlineData("https://skycd.github.io/Other/plugins.json", "SkyCD.Plugin.Sample.Config")]
    [InlineData("https://skycd.github.io/Example.Plugin/plugins.json", "Example.Plugin")]
    public void FallbackArtworkResolver_IgnoresOtherPublishers(string source, string packageId)
    {
        var package = new MarketplacePackage
        {
            SourceUri = new Uri(source),
            PackageId = packageId
        };

        Assert.Null(Fallback(package));
    }
}

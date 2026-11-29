using System;
using SkyCD.Plugin.Runtime.Marketplace.Models;
using SkyCD.Plugin.Runtime.Marketplace.Services;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class MarketplacePluginArtworkTests
{
    [Theory]
    [InlineData("https://skycd.github.io/SkyCD.Plugin.Sample.Config/plugins.json", null,
        "https://raw.githubusercontent.com/SkyCD/SkyCD.Plugin.Sample.Config/main/src/SkyCD.Plugin.Sample.Config/Assets/icon.ico")]
    [InlineData("https://example.com/publisher/plugins.json", "./icon.ico",
        "https://example.com/publisher/icon.ico")]
    [InlineData("https://example.com/publisher/plugins.json", "./example-plugin.ico",
        "https://example.com/publisher/example-plugin.ico")]
    [InlineData("https://example.com/publisher/plugins.json", "./../icon.ico", null)]
    [InlineData("https://example.com/publisher/plugins.json", null, null)]
    [InlineData("https://example.com/publisher/plugins.json", "https://elsewhere.example/icon.ico", null)]
    [InlineData("https://skycd.github.io/SkyCD.Plugin.Sample.Config/plugins.json", "Lucide:Archive", null)]
    public void IconAddressComesFromThePublisher(string manifest, string? icon, string? expected)
    {
        var package = new MarketplacePackage
        {
            SourceUri = new Uri(manifest),
            PackageId = "SkyCD.Plugin.Sample.Config",
            Icon = icon
        };

        Assert.Equal(expected, MarketplacePluginArtwork.GetIconUri(package)?.AbsoluteUri);
    }
}

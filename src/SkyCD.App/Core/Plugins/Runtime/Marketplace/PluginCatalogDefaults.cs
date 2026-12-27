using NuGet.Versioning;
using System;
using System.Linq;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;

namespace SkyCD.Plugin.Runtime.Marketplace;

/// <summary>SkyCD catalog endpoints and publisher artwork fallback for the marketplace package.</summary>
public static class PluginCatalogDefaults
{
    public static readonly Uri DefaultCatalogEndpoint =
        new("https://skycd.github.io/awesome-skycd/plugins.json");

    public static readonly Uri RetiredCatalogEndpoint =
        new("https://raw.githubusercontent.com/SkyCD/awesome-skycd/main/plugins.json");

    private static readonly PluginCatalogOptions BuiltInOptions = new()
    {
        CatalogEndpoints = [DefaultCatalogEndpoint],
        RetiredCatalogEndpoints = [RetiredCatalogEndpoint],
        FallbackArtworkResolver = ResolveFallbackArtwork
    };

    public static PluginCatalogOptions CreateOptions(NuGetVersion hostVersion) =>
        BuiltInOptions with { HostVersion = hostVersion };

    public static bool IsBuiltInCatalogEndpoint(Uri endpoint) =>
        BuiltInOptions.IsBuiltInCatalogEndpoint(endpoint);

    internal static Uri? ResolveFallbackArtwork(MarketplacePackage package)
    {
        var id = package.PackageId;
        if (!string.IsNullOrEmpty(package.Icon) ||
            id.Length > 100 || !id.StartsWith("SkyCD.Plugin.", StringComparison.OrdinalIgnoreCase) ||
            !IsFileName(id) ||
            !package.SourceUri.IsAbsoluteUri ||
            !string.Equals(package.SourceUri.AbsoluteUri, $"https://skycd.github.io/{id}/plugins.json",
                StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Preserve the repository's casing from its Pages URL for the case-sensitive source path.
        var repository = package.SourceUri.Segments[1].TrimEnd('/');
        return new Uri($"https://raw.githubusercontent.com/SkyCD/{repository}/main/src/{repository}/Assets/icon.ico");
    }

    private static bool IsFileName(string value) =>
        value.All(static character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_');
}

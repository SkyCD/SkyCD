using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;

namespace SkyCD.Plugin.Runtime.Marketplace.Documents;

public sealed class MarketplaceReleaseDocument
{
    public string PackageId { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string MinHostVersion { get; set; } = string.Empty;
    public string? MaxHostVersion { get; set; }
    public string[] Platforms { get; set; } = [];
    public string? DisplayName { get; set; }
    public string? Summary { get; set; }
    public string? License { get; set; }
    public string? ProjectUrl { get; set; }
    public string FeedText { get; set; } = string.Empty;
    public PluginCompatibilityStatus Status { get; set; }
    public PluginReleaseIncompatibility Reason { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? Icon { get; set; }
    public string? PackageContentBaseUrl { get; set; }
    public string? RegisteredPackageContentUrl { get; set; }
}

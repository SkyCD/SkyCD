using SkyCD.Database.CouchbaseLite.Attributes;
using SkyCD.Plugin.Runtime.Marketplace.Repositories;

namespace SkyCD.Plugin.Runtime.Marketplace.Documents;

[CouchbaseDocument("marketplace_package_search", typeof(MarketplacePackageSearchRepository))]
public sealed class MarketplacePackageSearchDocument
{
    public string Id { get; set; } = string.Empty;
    public string ManifestId { get; set; } = string.Empty;
    public string PackageId { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public string? Publisher { get; set; }
    public string SourceUrl { get; set; } = string.Empty;
    public string SourceHost { get; set; } = string.Empty;
}

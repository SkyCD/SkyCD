using System;
using SkyCD.Database.CouchbaseLite.Attributes;

namespace SkyCD.Plugin.Runtime.Marketplace.Documents;

[CouchbaseDocument("marketplace_manifests")]
public sealed class MarketplaceManifestDocument
{
    public string Id { get; set; } = string.Empty;
    public bool HasPackageSearchDocuments { get; set; }
    public string DocumentVersion { get; set; } = string.Empty;
    public MarketplaceReleaseDocument[] Releases { get; set; } = [];
    public string? Publisher { get; set; }
    public string? ProjectUrl { get; set; }
    public string[] PackageIds { get; set; } = [];
    public string? EnvironmentKey { get; set; }
    public DateTimeOffset FetchedAt { get; set; }
}

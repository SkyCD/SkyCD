using System;
using SkyCD.Database.CouchbaseLite.Attributes;

namespace SkyCD.Plugin.Runtime.Marketplace.Documents;

[CouchbaseDocument("marketplace_catalog")]
public sealed class MarketplaceCatalogDocument
{
    public string Id { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public string[] SourceUrls { get; set; } = [];
    public string? EnvironmentKey { get; set; }
    public DateTimeOffset FetchedAt { get; set; }
}

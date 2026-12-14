using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Couchbase.Repository;
using SkyCD.Plugin.Runtime.Marketplace.Documents;

namespace SkyCD.Plugin.Runtime.Marketplace.Transport;

public sealed class CouchbasePluginCatalogCache(
    IRepository<MarketplaceCatalogDocument> catalog,
    IRepository<MarketplaceManifestDocument> manifests) : IPluginCatalogCache
{
    private const string CatalogId = "catalog";

    public bool PersistsAcrossSessions => true;

    public Task<PluginCatalogCacheEntry?> GetCatalogAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var document = catalog.Get(CatalogId);
        return Task.FromResult(document is null ? null : new PluginCatalogCacheEntry(
            new Uri(document.Endpoint), document.SourceUrls, document.FetchedAt, document.EnvironmentKey));
    }

    public Task SetCatalogAsync(PluginCatalogCacheEntry entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        catalog.Save(CatalogId, new MarketplaceCatalogDocument
        {
            Endpoint = entry.Endpoint.AbsoluteUri,
            SourceUrls = entry.SourceUrls.ToArray(),
            EnvironmentKey = entry.EnvironmentKey,
            FetchedAt = entry.FetchedAt
        });
        return Task.CompletedTask;
    }

    public Task<PublisherManifestCacheEntry?> GetManifestAsync(Uri manifestUri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var document = manifests.Get(ManifestId(manifestUri));
        return Task.FromResult(document is null ? null : new PublisherManifestCacheEntry(
            manifestUri, document.DocumentVersion, document.Releases.Select(ReadRelease).ToArray(),
            document.Publisher, ParseUri(document.ProjectUrl), document.PackageIds, document.FetchedAt,
            document.EnvironmentKey));
    }

    public Task SetManifestAsync(PublisherManifestCacheEntry entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = ManifestId(entry.ManifestUri);
        manifests.Save(id, new MarketplaceManifestDocument
        {
            Id = id,
            DocumentVersion = entry.DocumentVersion,
            Releases = entry.Releases.Select(WriteRelease).ToArray(),
            Publisher = entry.Publisher,
            ProjectUrl = entry.ProjectUrl?.AbsoluteUri,
            PackageIds = entry.PackageIds.ToArray(),
            EnvironmentKey = entry.EnvironmentKey,
            FetchedAt = entry.FetchedAt
        });
        return Task.CompletedTask;
    }

    public Task RemoveManifestAsync(Uri manifestUri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        manifests.Delete(ManifestId(manifestUri));
        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        catalog.Delete(CatalogId);
        foreach (var manifest in manifests.GetAll())
        {
            manifests.Delete(manifest.Id);
        }

        return Task.CompletedTask;
    }

    private static CachedManifestRelease ReadRelease(MarketplaceReleaseDocument document) => new(
        document.PackageId, document.Version, Version.Parse(document.MinHostVersion),
        document.MaxHostVersion is { } maximum ? Version.Parse(maximum) : null,
        document.Platforms, document.DisplayName, document.Summary, document.License,
        document.ProjectUrl, document.FeedText,
        new CachedManifestReleaseCompatibility(document.Status, document.Reason, document.Message),
        document.Icon, ParseUri(document.PackageContentBaseUrl), ParseUri(document.RegisteredPackageContentUrl));

    private static MarketplaceReleaseDocument WriteRelease(CachedManifestRelease release) => new()
    {
        PackageId = release.PackageId,
        Version = release.Version,
        MinHostVersion = release.MinHostVersion.ToString(),
        MaxHostVersion = release.MaxHostVersion?.ToString(),
        Platforms = release.Platforms.ToArray(),
        DisplayName = release.DisplayName,
        Summary = release.Summary,
        License = release.License,
        ProjectUrl = release.ProjectUrl,
        FeedText = release.FeedText,
        Status = release.Compatibility.Status,
        Reason = release.Compatibility.Reason,
        Message = release.Compatibility.Message,
        Icon = release.Icon,
        PackageContentBaseUrl = release.PackageContentBaseUri?.AbsoluteUri,
        RegisteredPackageContentUrl = release.RegisteredPackageContentUri?.AbsoluteUri
    };

    private static string ManifestId(Uri uri) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));

    private static Uri? ParseUri(string? value) => value is null ? null : new Uri(value);
}

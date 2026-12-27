using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Plugin.Runtime.Marketplace.Documents;
using SkyCD.Plugin.Runtime.Marketplace.Repositories;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Transport;

namespace SkyCD.Plugin.Runtime.Marketplace.Transport;

public sealed class CouchbasePluginCatalogCache(
    IRepository<MarketplaceCatalogDocument> catalog,
    IRepository<MarketplaceManifestDocument> manifests,
    MarketplacePackageSearchRepository packages) : IPluginCatalogCache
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
        var id = ManifestId(manifestUri);
        var document = DatabaseGate.Run(manifests.Collection.Database, () =>
        {
            var stored = manifests.Get(id);
            if (stored is { HasPackageSearchDocuments: false })
            {
                SaveManifest(manifestUri, stored);
            }

            return stored;
        });
        return Task.FromResult(document is null ? null : new PublisherManifestCacheEntry(
            manifestUri, document.DocumentVersion, document.Releases.Select(ReadRelease).ToArray(),
            document.Publisher, ParseUri(document.ProjectUrl), document.PackageIds, document.FetchedAt,
            document.EnvironmentKey));
    }

    public Task SetManifestAsync(PublisherManifestCacheEntry entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SaveManifest(entry.ManifestUri, new MarketplaceManifestDocument
        {
            Id = ManifestId(entry.ManifestUri),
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

    public IReadOnlySet<(Uri SourceUri, string PackageId)> SearchPackages(string term, string unknownPublisher) =>
        packages.Search(term, unknownPublisher);

    private void SaveManifest(Uri sourceUri, MarketplaceManifestDocument manifest)
    {
        var documents = manifest.Releases.DistinctBy(release => release.PackageId)
            .Select(release => new MarketplacePackageSearchDocument
            {
                Id = HashId(manifest.Id + ":" + release.PackageId),
                ManifestId = manifest.Id,
                PackageId = release.PackageId,
                DisplayName = release.DisplayName,
                Publisher = string.IsNullOrWhiteSpace(manifest.Publisher) ? null : manifest.Publisher,
                SourceUrl = sourceUri.AbsoluteUri,
                SourceHost = sourceUri.Host
            }).ToArray();

        manifest.HasPackageSearchDocuments = true;
        UpdateManifest(manifest.Id, documents, () => manifests.Save(manifest.Id, manifest));
    }

    private void UpdateManifest(string manifestId, IReadOnlyList<MarketplacePackageSearchDocument> documents,
        Action update)
    {
        var retained = documents.Select(document => document.Id).ToHashSet(StringComparer.Ordinal);
        var database = manifests.Collection.Database;
        DatabaseGate.Run(database, () =>
        {
            var removed = packages.GetDocumentIds(manifestId).Where(id => !retained.Contains(id)).ToArray();
            DatabaseGate.InBatch(database, () =>
            {
                foreach (var id in removed)
                {
                    packages.Delete(id);
                }

                foreach (var document in documents)
                {
                    packages.Save(document.Id, document);
                }

                update();
            });
        });
    }

    public Task RemoveManifestAsync(Uri manifestUri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = ManifestId(manifestUri);
        UpdateManifest(id, [], () => manifests.Delete(id));
        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var database = manifests.Collection.Database;
        DatabaseGate.Run(database, () =>
        {
            var manifestIds = manifests.GetAll().Select(document => document.Id).ToArray();
            var packageIds = packages.GetAll().Select(document => document.Id).ToArray();
            DatabaseGate.InBatch(database, () =>
            {
                catalog.Delete(CatalogId);
                foreach (var id in manifestIds)
                {
                    manifests.Delete(id);
                }

                foreach (var id in packageIds)
                {
                    packages.Delete(id);
                }
            });
        });

        return Task.CompletedTask;
    }

    private static CachedManifestRelease ReadRelease(MarketplaceReleaseDocument document) => new(
        document.PackageId, document.Version, NuGetVersion.Parse(document.MinHostVersion),
        document.MaxHostVersion is { } maximum ? NuGetVersion.Parse(maximum) : null,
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

    private static string ManifestId(Uri uri) => HashId(uri.AbsoluteUri);

    private static string HashId(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static Uri? ParseUri(string? value) => value is null ? null : new Uri(value);
}

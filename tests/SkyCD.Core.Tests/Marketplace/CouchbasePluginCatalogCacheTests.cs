using NuGet.Versioning;
using System;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Plugin.Runtime.Marketplace.Documents;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;
using SkyCD.Plugin.Runtime.Marketplace.Repositories;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Services;
using SkyCD.Plugin.Runtime.Marketplace.Transport;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Transport;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Core.Tests.Marketplace;

public sealed class CouchbasePluginCatalogCacheTests
{
    [Fact]
    public async Task SearchesManifestFieldsAndKeepsSourceIdentityForDuplicatePackages()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.CreateDirectory("search"));
        var repositories = new RepositoryManager(database);
        var manifests = repositories.For<MarketplaceManifestDocument>();
        var packages = (MarketplacePackageSearchRepository)repositories.For<MarketplacePackageSearchDocument>();
        var cache = new CouchbasePluginCatalogCache(repositories.For<MarketplaceCatalogDocument>(), manifests, packages);
        var source = new Uri(PluginCatalogFixture.SourceAUri);
        var otherSource = new Uri(PluginCatalogFixture.SourceBUri);
        var release = new CachedManifestRelease("SkyCD.Plugin.Example", "1.0.0", new NuGetVersion(3, 0, 0), null, [],
            "Éditeur Audio", null, null, null, PluginCatalogFixture.FeedA,
            new CachedManifestReleaseCompatibility(PluginCompatibilityStatus.Compatible,
                PluginReleaseIncompatibility.None, "Compatible"));
        await cache.SetManifestAsync(new PublisherManifestCacheEntry(source, "first", [release, release],
            "Acme Publishing", null, [release.PackageId]), default);
        await cache.SetManifestAsync(new PublisherManifestCacheEntry(otherSource, "second",
            [release with { DisplayName = "Video Player" }], null, null, [release.PackageId]), default);

        var document = Assert.Single(manifests.GetAll(), item => item.Publisher == "Acme Publishing");
        document.HasPackageSearchDocuments = false;
        packages.Delete(Assert.Single(packages.GetDocumentIds(document.Id)));
        manifests.Save(document.Id, document);
        Assert.NotNull(await cache.GetManifestAsync(source, default));

        Assert.Equal((source, release.PackageId), Assert.Single(cache.SearchPackages("édiTEUR", "Unknown Publisher")));
        Assert.Equal((source, release.PackageId), Assert.Single(cache.SearchPackages("me publi", "Unknown Publisher")));
        Assert.Equal((source, release.PackageId), Assert.Single(cache.SearchPackages("lisher-a.test", "Unknown Publisher")));
        Assert.Equal((otherSource, release.PackageId), Assert.Single(cache.SearchPackages("known pub", "Unknown Publisher")));
        Assert.Equal(2, cache.SearchPackages("plugin.ex", "Unknown Publisher").Count);
        Assert.Empty(cache.SearchPackages("%", "Unknown Publisher"));

        await cache.RemoveManifestAsync(source, default);
        Assert.Empty(cache.SearchPackages("audio", "Unknown Publisher"));
    }

    [Fact]
    public async Task ReopenedCatalogUsesFreshDocumentsWithoutFetchingAndKeepsExpiredRowsOffline()
    {
        using var workspace = new TestWorkspace();
        var directory = workspace.CreateDirectory("marketplace");
        var options = PluginCatalogFixture.Options();
        var clock = new FixedClock(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));
        const string packageId = "SkyCD.Plugin.Example";
        var feed = new FakePluginFeed()
            .Serve(PluginCatalogFixture.CatalogUrl, PluginCatalogFixture.Catalog(PluginCatalogFixture.SourceAUri))
            .Serve(PluginCatalogFixture.SourceAUri, PluginCatalogFixture.Manifest(PluginCatalogFixture.FeedA,
                PluginCatalogFixture.Package(packageId, PluginCatalogFixture.Release("1.0.0"))))
            .ServeNuGetFeed(PluginCatalogFixture.FeedA, PluginCatalogFixture.FeedABase, (packageId, ["1.0.0"]));

        using (var database = new DatabaseManager())
        {
            using var catalog = Open(database, feed);
            var result = await catalog.GetCatalogAsync();
            Assert.NotNull(result.Snapshot.FindBestRelease(packageId));
        }

        using var reopenedDatabase = new DatabaseManager();
        var offlineFeed = new FakePluginFeed();
        using var reopened = Open(reopenedDatabase, offlineFeed);
        var fresh = await reopened.GetCatalogAsync();
        Assert.Equal(0, offlineFeed.RequestCount);
        Assert.Equal("Fixture publisher", Assert.Single(fresh.Snapshot.Packages).Publisher);
        Assert.Equal(new Uri("https://feed-a.test/api/packages/skycd.plugin.example/1.0.0/skycd.plugin.example.1.0.0.nupkg"),
            fresh.Snapshot.FindBestRelease(packageId)?.PackageContentUri);

        clock.Advance(options.CacheLifetime);
        var preview = Assert.IsType<PluginCatalogResult>(await reopened.ReadCachedAsync());
        Assert.Equal(0, offlineFeed.RequestCount);
        Assert.Equal("Fixture publisher", Assert.Single(preview.Snapshot.Packages).Publisher);
        Assert.Empty(preview.Snapshot.BestReleases);

        var offline = await reopened.GetCatalogAsync();
        Assert.True(offlineFeed.RequestCount > 0);
        Assert.Equal(PluginCatalogStatus.Offline, offline.Snapshot.CatalogStatus);
        Assert.Equal("Fixture publisher", Assert.Single(offline.Snapshot.Packages).Publisher);
        Assert.Empty(offline.Snapshot.BestReleases);

        await reopened.ResetLastKnownGoodAsync();
        Assert.Null(await reopened.ReadCachedAsync());

        PluginCatalog Open(DatabaseManager database, FakePluginFeed source)
        {
            database.Connect("default", directory);
            var repositories = new RepositoryManager(database);
            var cache = new CouchbasePluginCatalogCache(repositories.For<MarketplaceCatalogDocument>(),
                repositories.For<MarketplaceManifestDocument>(),
                (MarketplacePackageSearchRepository)repositories.For<MarketplacePackageSearchDocument>());
            return new PluginCatalog(options, cache, new HttpsPluginSourceFetcher(source, options.RequestTimeout), clock);
        }
    }
}

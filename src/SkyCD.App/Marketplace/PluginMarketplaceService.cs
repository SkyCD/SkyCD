using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Models;
using SkyCD.Runtime.PluginMarketplace.Marketplace.Services;
using SkyCD.Plugin.Runtime.Marketplace.Transport;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.Presentation.Marketplace;

namespace SkyCD.App.Marketplace;

/// <summary>
/// Desktop-side marketplace facade: the catalog supplies browsing data, the installer stages downloads and the
/// install-state source reports what is active or waiting for a restart.
/// </summary>
public sealed class PluginMarketplaceService(
    PluginCatalog catalog,
    CouchbasePluginCatalogCache cache,
    IPluginPackageInstaller installer,
    IPluginInstallStateSource installStates) : IPluginMarketplaceService, IDisposable
{
    private readonly MarketplacePluginArtwork artwork = new(catalog.Options);

    public Task<PluginCatalogSnapshot> LoadAsync(bool forceRefresh, CancellationToken cancellationToken) =>
        LoadAsync(forceRefresh, static _ => { }, cancellationToken, cancellationToken);

    public async Task<PluginCatalogSnapshot> LoadAsync(bool forceRefresh, Action<PluginCatalogSnapshot?> showSnapshot,
        CancellationToken cancellationToken, CancellationToken networkCancellation)
    {
        var cached = await catalog.ReadCachedAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        showSnapshot(cached?.Snapshot);
        networkCancellation.ThrowIfCancellationRequested();

        PluginCatalogResult result;
        if (!forceRefresh && cached is not null && catalog.IsFresh(cached))
        {
            result = cached;
        }
        else
        {
            result = forceRefresh
                ? await catalog.RefreshAsync(networkCancellation)
                : await catalog.GetCatalogAsync(networkCancellation);
            networkCancellation.ThrowIfCancellationRequested();
            showSnapshot(result.Snapshot);
        }

        return await artwork.LoadAsync(result.Snapshot, networkCancellation).ConfigureAwait(false);
    }

    public IReadOnlySet<(Uri SourceUri, string PackageId)> SearchPackages(string term) =>
        cache.SearchPackages(term, LocalizationService.Current.Get(TextKeys.PluginUnknownPublisher));

    /// <summary>Applies the saved repository list and invalidates the published snapshot when it changed.</summary>
    public Task ApplyRepositorySourcesAsync(IReadOnlyList<Uri> sources, CancellationToken cancellationToken = default) =>
        catalog.UpdateRepositorySourcesAsync(sources, cancellationToken);

    public Task<PluginInstallResult> StageInstallAsync(MarketplaceRelease release, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(release);
        var request = new PluginPackageRequest(
            release.FeedUri.AbsoluteUri,
            release.PackageId,
            release.Version.Normalized);
        return installer.StageInstallAsync(request, cancellationToken);
    }

    public IReadOnlyDictionary<string, PluginInstallState> GetInstallStates() => installStates.GetInstallStates();

    public void Dispose() => artwork.Dispose();
}

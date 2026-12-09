using System;
using SkyCD.Core.Storage;
using SkyCD.SDK.Capabilities.Storage;
using CblDatabase = Couchbase.Lite.Database;
using SkyCD.SDK.Services;

namespace SkyCD.Presentation.Catalog;

/// <summary>
/// Host storage for one plugin identity, scoped to the open catalog. Collection names are namespaced per
/// plugin so distinct plugins never collide, and the data lives in the open catalog database next to the core
/// collections. Unavailable when no catalog is open; use the application-scoped API for catalog-independent data.
/// </summary>
public sealed class PluginStorageApi(OpenCatalogState state, string pluginId) : IPluginDocumentService
{
    /// <inheritdoc />
    public IPluginCollection OpenCollection(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return PluginStorageCollections.Open(pluginId, GetDatabase(), name);
    }

    /// <inheritdoc />
    public IPluginTemporaryCollection CreateTemporaryCollection(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return PluginStorageCollections.CreateTemporary(GetDatabase(), name);
    }

    private CblDatabase GetDatabase() => state.Repository?.Collection?.Database
                                         ?? throw new PluginStorageUnavailableException();
}

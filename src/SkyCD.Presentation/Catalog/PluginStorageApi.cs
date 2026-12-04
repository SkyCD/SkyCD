using System;
using SkyCD.Presentation.Storage;
using SkyCD.SDK.Capabilities.Storage;

namespace SkyCD.Presentation.Catalog;

/// <summary>
/// Host storage for one plugin identity, scoped to the open catalog. Collection names are namespaced per
/// plugin so distinct plugins never collide, and the data lives in the open catalog database next to the core
/// collections. Unavailable when no catalog is open; use the application-scoped API for catalog-independent data.
/// </summary>
public sealed class PluginStorageApi(OpenCatalogState state, string pluginId) : IPluginStorageApi
{
    /// <inheritdoc />
    public IPluginCollection OpenCollection(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var database = state.Repository?.Collection?.Database
                       ?? throw new PluginStorageUnavailableException();
        return PluginStorageCollections.Open(pluginId, database, name);
    }
}

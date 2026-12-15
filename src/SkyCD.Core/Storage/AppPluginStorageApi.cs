using System;
using SkyCD.Database.CouchbaseLite;
using SkyCD.SDK.Capabilities.Storage;
using CblDatabase = Couchbase.Lite.Database;
using SkyCD.SDK.Services;

namespace SkyCD.Core.Storage;

/// <summary>
/// Host storage for one plugin identity, scoped to the application rather than the open catalog. Collections
/// live in the host's persistent working database, so the data survives SkyCD restarts and stays available
/// when no catalog is open. Namespacing and document semantics match the catalog-scoped storage exactly.
/// </summary>
public sealed class AppPluginStorageApi(CblDatabase database, string pluginId) : IPluginDatabaseService
{
    /// <inheritdoc />
    public IPluginTemporaryCollection CreateTemporaryCollection(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return PluginStorageCollections.CreateTemporary(database, name);
    }

    /// <inheritdoc />
    public void RunInBatch(Action operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        DatabaseGate.InBatch(database, operation);
    }

    /// <inheritdoc />
    public IPluginCollection OpenCollection(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return PluginStorageCollections.Open(pluginId, database, name);
    }
}

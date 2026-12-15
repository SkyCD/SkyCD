using System;
using SkyCD.Database.CouchbaseLite;
using SkyCD.SDK.Capabilities.Storage;
using SkyCD.SDK.Services;

namespace SkyCD.Core.Storage;

/// <summary>
/// Creates plugin-scoped views over the host's application database, so each plugin writes into its own
/// namespaced collections that are independent of the currently open catalog and survive restarts.
/// </summary>
public sealed class AppPluginStorageApiFactory(DatabaseManager databaseManager)
{
    /// <summary>Creates the application-scoped storage API for one plugin identity.</summary>
    public IPluginDatabaseService ForPlugin(string pluginId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        var database = databaseManager.GetDatabase();
        var storage = new AppPluginStorageApi(database, pluginId);
        if (string.Equals(pluginId, LegacyLoansStorageMigration.PluginId, StringComparison.OrdinalIgnoreCase))
        {
            LegacyLoansStorageMigration.CopyToPluginStorage(database, storage);
        }

        return storage;
    }
}

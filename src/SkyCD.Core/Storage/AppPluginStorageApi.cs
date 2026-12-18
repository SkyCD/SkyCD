using System;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Storage;
using SkyCD.SDK.Capabilities.Storage;
using SkyCD.SDK.Services;
using CblDatabase = Couchbase.Lite.Database;
using SkyCD.SDK.Models;

namespace SkyCD.Core.Storage;

/// <summary>
/// Host storage for one plugin identity, scoped to the application rather than the open catalog. Settings and
/// tables live in the host's persistent working database, so data survives restarts and stays available when
/// no catalog is open. The shared main table stores one isolated record per plugin.
/// </summary>
public sealed class AppPluginStorageApi(CblDatabase database, string pluginId) : IPluginDatabaseService
{
    /// <inheritdoc />
    public IPluginSettingsRepository<TSettings> OpenMainTable<TSettings>() where TSettings : class, IModel, new()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        var store = new PluginConfigurationStore(PluginStorageCollections.CreateConfigurationRepository(database));
        return new PluginSettingsRepository<TSettings>(pluginId, store);
    }

    /// <inheritdoc />
    public IPluginTableRepository<TRecord> OpenTable<TRecord>(string name) where TRecord : class, IPluginRecord
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return PluginTableRepository<TRecord>.Open(database, pluginId, name);
    }

    /// <inheritdoc />
    public IPluginTemporaryTableRepository<TRecord> CreateTemporaryTable<TRecord>(string name) where TRecord : class, IPluginRecord
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return PluginTemporaryTableRepository<TRecord>.Create(database, pluginId, name);
    }
}

internal sealed class PluginSettingsRepository<TSettings>(string pluginId, PluginConfigurationStore store)
    : IPluginSettingsRepository<TSettings>
    where TSettings : class, IModel, new()
{
    public TSettings Get() => store.GetSnapshot(pluginId, typeof(TSettings)).ToModel<TSettings>();

    public void Save(TSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        store.SaveSnapshot(pluginId, PluginSettingsSnapshot.FromModel(settings));
    }
}

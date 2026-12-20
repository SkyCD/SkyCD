using System;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Storage;
using SkyCD.SDK.Collections;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text.Json.Nodes;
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
    public IPluginSettingsCollection<TSettings, TId> GetSettingsCollection<TSettings, TId>() where TSettings : class, IModel<TId>, new() where TId : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        var store = new PluginConfigurationStore(PluginStorageCollections.CreateConfigurationRepository(database));
        return new PluginSettingsRepository<TSettings, TId>(pluginId, store);
    }

    /// <inheritdoc />
    public IPluginCollection<TRecord, TId> GetCollection<TRecord, TId>(string name) where TRecord : class, IModel<TId> where TId : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return PluginTableRepository<TRecord, TId>.Open(database, pluginId, name);
    }

    /// <inheritdoc />
    public IPluginTemporaryCollection<TRecord, TId> CreateTemporaryCollection<TRecord, TId>(string name) where TRecord : class, IModel<TId> where TId : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return PluginTemporaryTableRepository<TRecord, TId>.Create(database, pluginId, name);
    }
}

internal sealed class PluginSettingsRepository<TSettings, TId>(string pluginId, PluginConfigurationStore store)
    : IPluginSettingsCollection<TSettings, TId>
    where TSettings : class, IModel<TId>, new()
    where TId : notnull
{
    private EventHandler<TSettings>? changed;
    private EventHandler<string>? subscription;
    private PluginSettingsSnapshot? lastPublished;
    private IQueryable<TSettings> Query => new[] { Get() }.AsQueryable();
    public Type ElementType => typeof(TSettings);
    public Expression Expression => Query.Expression;
    public IQueryProvider Provider => Query.Provider;
    public IEnumerator<TSettings> GetEnumerator() => Query.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public bool IsReadOnly => false;
    public event EventHandler<TSettings>? Changed
    {
        add
        {
            if (changed is null)
            {
                lastPublished = store.GetSnapshot(pluginId, typeof(TSettings));
                subscription = OnSettingsChanged;
                store.Changed += subscription;
            }
            changed += value;
        }
        remove
        {
            changed -= value;
            if (changed is null)
            {
                store.Changed -= subscription;
                subscription = null;
                lastPublished = null;
            }
        }
    }

    private void OnSettingsChanged(object? sender, string id)
    {
        if (!string.Equals(id, pluginId, StringComparison.OrdinalIgnoreCase)) return;
        var current = store.GetSnapshot(pluginId, typeof(TSettings));
        if (lastPublished is not null && JsonNode.DeepEquals(lastPublished.Values, current.Values)) return;
        lastPublished = current;
        if (changed is not { } handlers) return;
        foreach (EventHandler<TSettings> handler in handlers.GetInvocationList())
        {
            try { handler(this, current.ToModel<TSettings>()); }
            catch (Exception exception) { SkyCD.SDK.Plugins.PluginFailure.Publish(handler.Method.DeclaringType ?? typeof(TSettings), "storage", exception); }
        }
    }
    public TSettings Get() => store.GetSnapshot(pluginId, typeof(TSettings)).ToModel<TSettings>();
    public TSettings? FindById(TId id)
    {
        var value = Get();
        return EqualityComparer<TId>.Default.Equals(id, value.Id) ? value : null;
    }
    public void Save(TSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        store.SaveSnapshot(pluginId, PluginSettingsSnapshot.FromModel(settings));
    }
    public void Add(TSettings item) => Save(item);
    public bool Contains(TSettings item) => FindById(item.Id) is not null;
    public bool Remove(TSettings item)
    {
        if (!Contains(item)) return false;
        Clear();
        return true;
    }
    public void Clear() => store.ClearSettings(pluginId);
}

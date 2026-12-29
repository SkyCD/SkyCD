using System;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Storage;
using SkyCD.SDK.Database.PluginData;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using CblDatabase = Couchbase.Lite.Database;
using SkyCD.SDK.Database.Collections;

namespace SkyCD.Core.Storage;

/// <summary>
/// Host storage for one plugin identity, scoped to the application rather than the open catalog. Settings and
/// tables live in the host's persistent working database, so data survives restarts and stays available when
/// no catalog is open. The shared main table stores one isolated record per plugin.
/// </summary>
public sealed class AppPluginStorageApi(CblDatabase database, string pluginId) : IPluginDatabaseService
{
    private readonly PluginStorageTransactions transactions = new(database, pluginId);

    /// <inheritdoc />
    public IPluginSettingsCollection<TSettings, TId> GetSettingsCollection<TSettings, TId>() where TSettings : class, IModel<TId>, new() where TId : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        transactions.EnsureAccess();
        var store = new PluginConfigurationStore(PluginStorageCollections.CreateConfigurationRepository(database),
            transactions.AfterCommit);
        return new PluginSettingsRepository<TSettings, TId>(pluginId, store, transactions);
    }

    /// <inheritdoc />
    public IPluginCollection<TRecord, TId> GetCollection<TRecord, TId>(string name) where TRecord : class, IModel<TId> where TId : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        transactions.EnsureAccess();
        return PluginTableRepository<TRecord, TId>.Open(database, pluginId, name, transactions);
    }

    /// <inheritdoc />
    public ITemporaryCollection<TRecord, TId> CreateTemporaryCollection<TRecord, TId>(string name) where TRecord : class, IModel<TId> where TId : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        transactions.EnsureAccess();
        return PluginTemporaryTableRepository<TRecord, TId>.Create(database, pluginId, name, transactions);
    }
}

internal sealed class PluginSettingsRepository<TSettings, TId>(string pluginId, PluginConfigurationStore store,
    PluginStorageTransactions transactions) : IPluginSettingsCollection<TSettings, TId>
    where TSettings : class, IModel<TId>, new()
    where TId : notnull
{
    private EventHandler<TSettings>? changed;
    private EventHandler<string>? subscription;
    private PluginSettingsSnapshot? lastPublished;
    private IQueryable<TSettings> Query => ReadSettings().AsQueryable();

    private IEnumerable<TSettings> ReadSettings()
    {
        yield return Get();
    }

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
    public Task<TResult> InTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation,
        Func<Task>? onRollback = null, CancellationToken cancellationToken = default) =>
        transactions.RunAsync(operation, onRollback, cancellationToken);

    public TSettings Get()
    {
        transactions.EnsureAccess();
        return store.GetSnapshot(pluginId, typeof(TSettings)).ToModel<TSettings>();
    }
    public TSettings? FindById(TId id)
    {
        var value = Get();
        return EqualityComparer<TId>.Default.Equals(id, value.Id) ? value : null;
    }
    public void Save(TSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        transactions.EnsureAccess();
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
    public void Clear()
    {
        transactions.EnsureAccess();
        store.ClearSettings(pluginId);
    }
}

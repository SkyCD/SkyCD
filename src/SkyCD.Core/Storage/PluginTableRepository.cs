using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Couchbase.Lite;
using Couchbase.Lite.Query;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Plugin.Runtime.Storage;
using SkyCD.SDK.Capabilities.Storage;
using CblCollection = Couchbase.Lite.Collection;
using CblDatabase = Couchbase.Lite.Database;

namespace SkyCD.Core.Storage;

internal static class PluginTableRepositoryResult
{
    internal const string Name = "queryResult";
}

internal sealed class PluginTableRepository<TRecord> : IPluginTableRepository<TRecord>, IPluginTableQueryBackend
    where TRecord : class, IPluginRecord
{
    private readonly CblDatabase database;
    private readonly CblCollection collection;
    private readonly Func<bool>? isDisposed;

    private PluginTableRepository(CblDatabase database, CblCollection collection, string name, Func<bool>? isDisposed)
    {
        this.database = database;
        this.collection = collection;
        this.isDisposed = isDisposed;
        Name = name;
        Provider = new PluginTableQueryProvider(this);
    }

    public string Name { get; }

    internal PluginTableQueryProvider Provider { get; }

    Type IPluginTableQueryBackend.RecordType => typeof(TRecord);

    internal static PluginTableRepository<TRecord> Open(CblDatabase database, string pluginId, string name) =>
        new(database, PluginStorageCollections.OpenPluginCollection(pluginId, database, name), name, null);

    internal static PluginTableRepository<TRecord> OpenTemporary(CblDatabase database, CblCollection collection,
        string name, Func<bool> isDisposed) =>
        new(database, collection, name, isDisposed);

    public IQueryable<TRecord> Query()
    {
        EnsureAvailable();
        return new PluginTableDocumentQuery<TRecord>(Provider, null);
    }

    public TRecord? Get(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        EnsureAvailable();
        return DatabaseGate.Run(database, () =>
        {
            using var document = collection.GetDocument(id);
            return document is null ? null : ReadRecord(document.ToJSON());
        });
    }

    public IReadOnlyList<TRecord> GetAll() => Query().ToList();

    public void Upsert(TRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.Id);
        EnsureAvailable();
        var json = PluginModelSerializer.Serialize(record, typeof(TRecord));
        if (!json.ContainsKey("id") || json["id"] is not JsonValue idValue
            || !idValue.TryGetValue<string>(out var serializedId) || string.IsNullOrWhiteSpace(serializedId))
        {
            json["id"] = record.Id;
        }

        DatabaseGate.Run(database, () =>
        {
            using var document = new MutableDocument(record.Id);
            document.SetJSON(json.ToJsonString());
            collection.Save(document);
        });
    }

    public bool Delete(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        EnsureAvailable();
        return DatabaseGate.Run(database, () =>
        {
            using var document = collection.GetDocument(id);
            if (document is null)
            {
                return false;
            }

            collection.Delete(document);
            return true;
        });
    }

    internal void EnsureAvailable()
    {
        if (isDisposed?.Invoke() == true)
        {
            throw new ObjectDisposedException(nameof(IPluginTemporaryTableRepository<TRecord>));
        }
    }

    public TResult ReadQuery<TResult>(Func<Collection, IQuery> createQuery,
        Func<IResultSet, TResult> project)
    {
        EnsureAvailable();
        return DatabaseGate.Run(database, () =>
        {
            using var query = createQuery(collection);
            using var results = query.Execute();
            return project(results);
        });
    }

    public object ReadRecord(DictionaryObject dictionary) => ReadRecord(dictionary.ToJSON());

    internal TRecord ReadRecord(string json)
    {
        var node = JsonNode.Parse(json) as JsonObject;
        return PluginModelSerializer.Deserialize<TRecord>(node);
    }
}

internal sealed class PluginTemporaryTableRepository<TRecord> : IPluginTemporaryTableRepository<TRecord>
    where TRecord : class, IPluginRecord
{
    private readonly CblDatabase database;
    private readonly string collectionName;
    private readonly PluginTableRepository<TRecord> inner;
    private bool disposed;

    private PluginTemporaryTableRepository(CblDatabase database, CblCollection collection, string collectionName,
        string name)
    {
        this.database = database;
        this.collectionName = collectionName;
        inner = PluginTableRepository<TRecord>.OpenTemporary(database, collection, name, () => disposed);
    }

    public string Name => inner.Name;

    internal static PluginTemporaryTableRepository<TRecord> Create(CblDatabase database, string pluginId, string name)
    {
        var collection = PluginStorageCollections.CreateTemporaryCollection(database, out var collectionName);
        _ = pluginId;
        return new PluginTemporaryTableRepository<TRecord>(database, collection, collectionName, name);
    }

    public IQueryable<TRecord> Query()
    {
        EnsureAvailable();
        return inner.Query();
    }

    public TRecord? Get(string id)
    {
        EnsureAvailable();
        return inner.Get(id);
    }

    public IReadOnlyList<TRecord> GetAll()
    {
        EnsureAvailable();
        return inner.GetAll();
    }

    public void Upsert(TRecord record)
    {
        EnsureAvailable();
        inner.Upsert(record);
    }

    public bool Delete(string id)
    {
        EnsureAvailable();
        return inner.Delete(id);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        PluginStorageCollections.DeleteTemporaryCollection(database, collectionName);
    }

    private void EnsureAvailable() => ObjectDisposedException.ThrowIf(disposed, this);
}

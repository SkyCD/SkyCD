using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Couchbase.Lite;
using Couchbase.Lite.Query;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Plugin.Runtime.Storage;
using SkyCD.SDK.Database.PluginData;
using SkyCD.SDK.Database.Collections;
using System.Collections;
using Expression = System.Linq.Expressions.Expression;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CblCollection = Couchbase.Lite.Collection;
using CblDatabase = Couchbase.Lite.Database;

namespace SkyCD.Core.Storage;

internal static class PluginTableRepositoryResult
{
    internal const string Name = "queryResult";
}

internal sealed class PluginTableRepository<TRecord, TId> : IPluginCollection<TRecord, TId>, IPluginTableQueryBackend
    where TRecord : class, IModel<TId>
    where TId : notnull
{
    private readonly CblDatabase database;
    private readonly CblCollection collection;
    private readonly Func<bool>? isDisposed;
    private readonly PluginStorageTransactions? transactions;
    private readonly Type implementationType;
    private readonly CollectionChangeSubscriptions<TRecord> notifications;
    private EventHandler<TRecord>? changed;
    private EventHandler<TRecord>? subscription;

    private PluginTableRepository(CblDatabase database, CblCollection collection, string name, Func<bool>? isDisposed,
        Type? implementationType = null, PluginStorageTransactions? transactions = null)
    {
        this.database = database;
        this.collection = collection;
        this.isDisposed = isDisposed;
        this.transactions = transactions;
        this.implementationType = implementationType ?? typeof(TRecord);
        Name = name;
        Provider = new PluginTableQueryProvider(this);
        notifications = PluginCollectionNotifications<TRecord>.For(database, collection.Scope.Name + "/" + collection.Name);
    }

    public string Name { get; }

    internal PluginTableQueryProvider Provider { get; }
    IQueryProvider IQueryable.Provider => Provider;
    public Type ElementType => typeof(TRecord);
    public Expression Expression => Query().Expression;
    public IEnumerator<TRecord> GetEnumerator() => Query().GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public bool IsReadOnly => false;
    public event EventHandler<TRecord>? Changed
    {
        add
        {
            if (changed is null)
            {
                subscription = PublishChange;
                notifications.Add(subscription);
            }
            changed += value;
        }
        remove
        {
            changed -= value;
            if (changed is null && subscription is not null)
            {
                notifications.Remove(subscription);
                subscription = null;
            }
        }
    }

    private void PublishChange(object? sender, TRecord model)
    {
        if (changed is not { } subscribers) return;
        foreach (EventHandler<TRecord> handler in subscribers.GetInvocationList())
        {
            try { handler(this, model); }
            catch (Exception exception) { SkyCD.SDK.Plugins.PluginFailure.Publish(handler.Method.DeclaringType ?? typeof(TRecord), "storage", exception); }
        }
    }
    public TRecord? this[TId id]
    {
        get => FindById(id);
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!EqualityComparer<TId>.Default.Equals(id, value.Id)) throw new ArgumentException("The record ID must match the key.", nameof(value));
            Add(value);
        }
    }
    public bool Contains(TRecord item) => FindById(item.Id) is not null;
    public bool Remove(TRecord item) => Delete(item.Id);
    public void Clear()
    {
        EnsureAvailable();
        var removed = new List<TRecord>();
        DatabaseGate.InBatch(database, () =>
        {
            foreach (var item in Query().ToList())
            {
                using var document = collection.GetDocument(DocumentId(item.Id));
                if (document is null) continue;
                collection.Delete(document);
                removed.Add(item);
            }
        });
        foreach (var item in removed) Publish(item);
    }
    private static string DocumentId(TId id)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (id is string text) { ArgumentException.ThrowIfNullOrWhiteSpace(text); return text; }
        return "typed:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(id, PluginModelSerializer.Options)));
    }


    Type IPluginTableQueryBackend.RecordType => typeof(TRecord);

    internal static PluginTableRepository<TRecord, TId> Open(CblDatabase database, string pluginId, string name,
        PluginStorageTransactions transactions) =>
        new(database, PluginStorageCollections.OpenPluginCollection<TId>(pluginId, database, name), name, null,
            transactions: transactions);

    internal static PluginTableRepository<TRecord, TId> OpenTemporary(CblDatabase database, CblCollection collection,
        string name, Func<bool> isDisposed, PluginStorageTransactions? transactions = null) =>
        new(database, collection, name, isDisposed, transactions: transactions);

    internal static PluginTableRepository<TRecord, TId> OpenTemporary<TImplementation>(CblDatabase database,
        CblCollection collection, string name, Func<bool> isDisposed) where TImplementation : TRecord =>
        new(database, collection, name, isDisposed, typeof(TImplementation));

    public IQueryable<TRecord> Query()
    {
        EnsureAvailable();
        return new PluginTableDocumentQuery<TRecord>(Provider, null);
    }

    public TRecord? FindById(TId id)
    {
        ArgumentNullException.ThrowIfNull(id);
        EnsureAvailable();
        return DatabaseGate.Run(database, () =>
        {
            using var document = collection.GetDocument(DocumentId(id));
            return document is null ? null : ReadRecord(document.ToJSON());
        });
    }

    public IReadOnlyList<TRecord> GetAll() => Query().ToList();

    public void Add(TRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(record.Id);
        EnsureAvailable();
        var json = PluginModelSerializer.Serialize(record, implementationType);
        json["id"] = JsonSerializer.SerializeToNode(record.Id, PluginModelSerializer.Options);
        var changed = DatabaseGate.Run(database, () =>
        {
            var id = DocumentId(record.Id);
            using var previous = collection.GetDocument(id);
            if (previous is not null && JsonNode.DeepEquals(JsonNode.Parse(previous.ToJSON()), json)) return false;
            using var document = new MutableDocument(id);
            document.SetJSON(json.ToJsonString());
            collection.Save(document);
            return true;
        });
        if (changed && notifications.HasSubscribers) Publish(ReadRecord(json.ToJsonString()));
    }

    private bool Delete(TId id)
    {
        EnsureAvailable();
        var removed = DatabaseGate.Run(database, () =>
        {
            using var document = collection.GetDocument(DocumentId(id));
            if (document is null) return null;
            var record = ReadRecord(document.ToJSON());
            collection.Delete(document);
            return record;
        });
        if (removed is null) return false;
        Publish(removed);
        return true;
    }

    public Task<TResult> InTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation,
        Func<Task>? onRollback = null, CancellationToken cancellationToken = default)
    {
        EnsureAvailable();
        return (transactions ?? throw new NotSupportedException("This collection does not support transactions."))
            .RunAsync(operation, onRollback, cancellationToken);
    }

    private void Publish(TRecord record)
    {
        if (!notifications.HasSubscribers)
            return;

        if (transactions is null)
            notifications.Publish(this, record);
        else
            transactions.AfterCommit(() => notifications.Publish(this, record));
    }

    internal void EnsureAvailable()
    {
        transactions?.EnsureAccess();
        if (isDisposed?.Invoke() == true)
        {
            throw new ObjectDisposedException(nameof(ITemporaryCollection<TRecord, TId>));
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
        return (TRecord)PluginModelSerializer.Deserialize(implementationType, node);
    }
}

internal sealed class PluginTemporaryTableRepository<TRecord, TId> : ITemporaryCollection<TRecord, TId>
    where TRecord : class, IModel<TId>
    where TId : notnull
{
    private readonly CblDatabase database;
    private readonly string collectionName;
    private readonly PluginTableRepository<TRecord, TId> inner;
    private bool disposed;

    private PluginTemporaryTableRepository(CblDatabase database, CblCollection collection, string collectionName,
        string name, PluginStorageTransactions transactions)
    {
        this.database = database;
        this.collectionName = collectionName;
        inner = PluginTableRepository<TRecord, TId>.OpenTemporary(database, collection, name, () => disposed, transactions);
    }

    public string Name => inner.Name;

    internal static PluginTemporaryTableRepository<TRecord, TId> Create(CblDatabase database, string pluginId, string name, PluginStorageTransactions transactions)
    {
        var collection = PluginStorageCollections.CreateTemporaryCollection(database, out var collectionName);
        _ = pluginId;
        return new PluginTemporaryTableRepository<TRecord, TId>(database, collection, collectionName, name, transactions);
    }

    public event EventHandler<TRecord>? Changed { add => inner.Changed += value; remove => inner.Changed -= value; }
    public Type ElementType => inner.ElementType;
    public Expression Expression => inner.Expression;
    public IQueryProvider Provider => inner.Provider;
    public IEnumerator<TRecord> GetEnumerator() => inner.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public bool IsReadOnly => false;
    public TRecord? this[TId id] { get => inner[id]; set => inner[id] = value; }
    public TRecord? FindById(TId id) => inner.FindById(id);
    public void Add(TRecord record) => inner.Add(record);
    public bool Remove(TRecord record) => inner.Remove(record);
    public bool Contains(TRecord record) => inner.Contains(record);
    public void Clear() => inner.Clear();

    public Task<TResult> InTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation,
        Func<Task>? onRollback = null, CancellationToken cancellationToken = default) =>
        inner.InTransactionAsync(operation, onRollback, cancellationToken);

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        inner.Clear();
        PluginStorageCollections.DeleteTemporaryCollection(database, collectionName);
        disposed = true;
    }

    private void EnsureAvailable() => ObjectDisposedException.ThrowIf(disposed, this);
}

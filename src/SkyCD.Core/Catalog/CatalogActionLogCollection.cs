using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using Couchbase.Lite;
using SkyCD.Core.Storage;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Collections;
using SkyCD.SDK.Models;
using SkyCD.SDK.Plugins;

namespace SkyCD.Core.Catalog;

/// <summary>Queries the committed audit records for one working catalog.</summary>
internal sealed class CatalogActionLogCollection : ICatalogActionLogCollection, IAsyncEnumerable<CatalogAction>, IDisposable
{
    private readonly Collection collection;
    private readonly PluginTableRepository<CatalogAction, string> repository;
    private readonly IQueryable<CatalogAction> query;
    private readonly Action verifyAccess;
    private readonly HashSet<string> collectionNames;
    private readonly object gate = new();
    private ListenerToken? listener;
    private EventHandler<CatalogAction>? changed;
    private readonly Queue<string> pending = new();
    private bool publishing;
    private bool disposed;

    public CatalogActionLogCollection(CatalogDocumentRepository catalog, Action verifyAccess)
    {
        this.verifyAccess = verifyAccess;
        collection = catalog.Collection.Database.GetCollection(CatalogActionLog.CollectionName)!;
        repository = PluginTableRepository<CatalogAction, string>.OpenTemporary(collection.Database, collection,
            CatalogActionLog.CollectionName, () => { verifyAccess(); return disposed; });
        var name = catalog.Collection.Name;
        var properties = CatalogCollectionNames.Sibling(name, typeof(CatalogPropertiesDocument), "catalog_properties");
        var tags = CatalogCollectionNames.Sibling(name, typeof(TagDocument), "tags");
        var collections = CatalogCollectionNames.Sibling(name, typeof(VirtualCollectionDocument), "collections");
        collectionNames = [name, properties, tags, collections];
        query = repository.Query().Where(action => action.CollectionName == name || action.CollectionName == properties ||
            action.CollectionName == tags || action.CollectionName == collections);
    }

    public Type ElementType => query.ElementType;
    public Expression Expression => query.Expression;
    public IQueryProvider Provider => query.Provider;
    public IEnumerator<CatalogAction> GetEnumerator() => query.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public IAsyncEnumerator<CatalogAction> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        ((IAsyncEnumerable<CatalogAction>)query).GetAsyncEnumerator(cancellationToken);
    public CatalogAction? FindById(string id)
    {
        verifyAccess();
        ObjectDisposedException.ThrowIf(disposed, this);
        var entry = repository.FindById(id);
        return entry is not null && collectionNames.Contains(entry.CollectionName) ? entry : null;
    }

    public event EventHandler<CatalogAction>? Changed
    {
        add
        {
            verifyAccess();
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                listener ??= collection.AddChangeListener(OnChanged);
                changed += value;
            }
        }
        remove
        {
            ListenerToken? token = null;
            lock (gate)
            {
                changed -= value;
                if (changed is null) { token = listener; listener = null; pending.Clear(); }
            }
            if (token is { } current) collection.RemoveChangeListener(current);
        }
    }

    private void OnChanged(object? sender, CollectionChangedEventArgs args)
    {
        lock (gate)
        {
            if (disposed || changed is null) return;
            foreach (var id in args.DocumentIDs) pending.Enqueue(id);
            if (publishing) return;
            publishing = true;
        }
        _ = System.Threading.Tasks.Task.Run(PublishChanges);
    }

    private void PublishChanges()
    {
        while (true)
        {
            string id;
            EventHandler<CatalogAction>? handlers;
            lock (gate)
            {
                if (disposed || pending.Count == 0)
                {
                    publishing = false;
                    return;
                }
                id = pending.Dequeue();
                handlers = changed;
            }
            if (handlers is null) continue;
            try
            {
                if (FindById(id) is not { } entry) continue;
                foreach (EventHandler<CatalogAction> handler in handlers.GetInvocationList())
                {
                    try { handler(this, entry); }
                    catch (Exception exception) { PluginFailure.Publish(handler.Method.DeclaringType ?? typeof(CatalogActionLogCollection), "catalog-action-log", exception); }
                }
            }
            catch (ObjectDisposedException) { }
            catch (Exception exception) { PluginFailure.Publish(typeof(CatalogActionLogCollection), "catalog-action-log", exception); }
        }
    }

    public void Dispose()
    {
        ListenerToken? token;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            changed = null;
            pending.Clear();
            token = listener;
            listener = null;
        }
        if (token is { } current) collection.RemoveChangeListener(current);
    }
}

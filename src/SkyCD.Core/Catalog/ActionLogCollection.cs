using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using Couchbase.Lite;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.Storage;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Collections;
using SkyCD.SDK.Models;
using SkyCD.SDK.Plugins;

namespace SkyCD.Core.Catalog;

/// <summary>Queries committed actions within a supplied collection scope.</summary>
internal sealed class ActionLogCollection : IActionLogCollection, IAsyncEnumerable<IActionLogItem>, IDisposable
{
    private readonly Collection collection;
    private readonly PluginTableRepository<IActionLogItem, Guid> repository;
    private readonly IQueryable<IActionLogItem> query;
    private readonly Action verifyAccess;
    private readonly Func<IActionLogItem, bool> inScope;
    private readonly object gate = new();
    private ListenerToken? listener;
    private EventHandler<IActionLogItem>? changed;
    private readonly Queue<Guid> pending = new();
    private bool publishing;
    private bool disposed;

    public ActionLogCollection(Collection collection, Expression<Func<IActionLogItem, bool>> scope, Action verifyAccess)
    {
        this.verifyAccess = verifyAccess;
        this.collection = collection;
        inScope = scope.Compile();
        repository = PluginTableRepository<IActionLogItem, Guid>.OpenTemporary<ActionLogItem>(collection.Database, collection,
            ActionLogStore.CollectionName, () => { verifyAccess(); return disposed; });
        query = repository.Query().Where(scope);
    }

    public static ActionLogCollection ForCatalog(CatalogDocumentRepository catalog, Action verifyAccess)
    {
        var collection = catalog.Collection.Database.GetCollection(ActionLogStore.CollectionName)!;
        var name = catalog.Collection.Name;
        var properties = CatalogCollectionNames.Sibling(name, typeof(CatalogPropertiesDocument), "catalog_properties");
        var tags = CatalogCollectionNames.Sibling(name, typeof(TagDocument), "tags");
        var collections = CatalogCollectionNames.Sibling(name, typeof(VirtualCollectionDocument), "collections");
        return new ActionLogCollection(collection, action => action.CollectionName == name || action.CollectionName == properties ||
            action.CollectionName == tags || action.CollectionName == collections, verifyAccess);
    }

    public Type ElementType => query.ElementType;
    public Expression Expression => query.Expression;
    public IQueryProvider Provider => query.Provider;
    public IEnumerator<IActionLogItem> GetEnumerator() => query.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public IAsyncEnumerator<IActionLogItem> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        ((IAsyncEnumerable<IActionLogItem>)query).GetAsyncEnumerator(cancellationToken);
    public IActionLogItem? FindById(Guid id)
    {
        verifyAccess();
        ObjectDisposedException.ThrowIf(disposed, this);
        var entry = DatabaseGate.Run(collection.Database, () =>
        {
            using var document = collection.GetDocument(id.ToString("N"));
            return document is null ? null : repository.ReadRecord(document.ToJSON());
        });
        return entry is not null && inScope(entry) ? entry : null;
    }

    public event EventHandler<IActionLogItem>? Changed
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
            foreach (var id in args.DocumentIDs)
            {
                if (Guid.TryParse(id, out var actionId)) pending.Enqueue(actionId);
            }
            if (publishing) return;
            publishing = true;
        }
        _ = System.Threading.Tasks.Task.Run(PublishChanges);
    }

    private void PublishChanges()
    {
        while (true)
        {
            Guid id;
            EventHandler<IActionLogItem>? handlers;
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
                foreach (EventHandler<IActionLogItem> handler in handlers.GetInvocationList())
                {
                    try { handler(this, entry); }
                    catch (Exception exception) { PluginFailure.Publish(handler.Method.DeclaringType ?? typeof(ActionLogCollection), "catalog-action-log", exception); }
                }
            }
            catch (ObjectDisposedException) { }
            catch (Exception exception) { PluginFailure.Publish(typeof(ActionLogCollection), "catalog-action-log", exception); }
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

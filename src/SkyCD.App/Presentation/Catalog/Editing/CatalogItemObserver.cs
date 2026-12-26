using System;
using System.Collections.Generic;
using System.Linq;
using Couchbase.Lite;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.Plugins;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogItemObserver(Collection collection, IQueryable<CatalogItem> items, object eventSource) : IDisposable
{
    private readonly object gate = new();
    private readonly Dictionary<string, CatalogItem> snapshots = new(StringComparer.Ordinal);
    private ListenerToken? listener;
    private EventHandler<CatalogItem>? changed;

    public event EventHandler<CatalogItem>? Changed
    {
        add
        {
            lock (gate)
            {
                if (listener is null)
                {
                    foreach (var item in items) snapshots[item.Id] = item;
                    listener = collection.AddChangeListener(OnChanged);
                }
                changed += value;
            }
        }
        remove
        {
            ListenerToken? token = null;
            lock (gate)
            {
                changed -= value;
                if (changed is null) token = Stop();
            }
            RemoveListener(token);
        }
    }

    private void OnChanged(object? sender, CollectionChangedEventArgs args)
    {
        try { PublishChanges(args); }
        catch (Exception exception) { PluginFailure.Publish(typeof(CatalogItemObserver), "catalog-change", exception); }
    }

    private void PublishChanges(CollectionChangedEventArgs args)
    {
        foreach (var id in args.DocumentIDs)
        {
            CatalogItem? affected;
            EventHandler<CatalogItem>? handlers;
            lock (gate)
            {
                if (listener is null) return;
                snapshots.TryGetValue(id, out var previous);
                var current = items.Where(item => item.Id == id).Take(1).ToList().SingleOrDefault();
                if (current == previous) continue;
                if (current is null) snapshots.Remove(id);
                else snapshots[id] = current;
                affected = current ?? previous;
                handlers = changed;
            }
            if (affected is null || handlers is null) continue;
            foreach (EventHandler<CatalogItem> handler in handlers.GetInvocationList())
            {
                try { handler(eventSource, affected); }
                catch (Exception exception) { PluginFailure.Publish(handler.Method.DeclaringType ?? typeof(CatalogItemObserver), "catalog-change", exception); }
            }
        }
    }

    private ListenerToken? Stop()
    {
        var token = listener;
        listener = null;
        snapshots.Clear();
        return token;
    }

    private void RemoveListener(ListenerToken? token)
    {
        if (token is { } current) collection.RemoveChangeListener(current);
    }

    public void Dispose()
    {
        ListenerToken? token;
        lock (gate)
        {
            changed = null;
            token = Stop();
        }
        RemoveListener(token);
    }
}

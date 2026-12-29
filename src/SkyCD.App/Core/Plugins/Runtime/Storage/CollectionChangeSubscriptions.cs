using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Plugins;

namespace SkyCD.Plugin.Runtime.Storage;

/// <summary>Shares change notifications without retaining obsolete plugin collection handles.</summary>
public sealed class CollectionChangeSubscriptions<T>
{
    private readonly object gate = new();
    private readonly List<WeakReference<EventHandler<T>>> subscribers = [];

    internal bool HasSubscribers
    {
        get
        {
            lock (gate) return subscribers.Count != 0;
        }
    }

    public void Add(EventHandler<T> handler)
    {
        lock (gate) subscribers.Add(new(handler));
    }

    public void Remove(EventHandler<T> handler)
    {
        lock (gate)
        {
            var index = subscribers.FindLastIndex(reference => reference.TryGetTarget(out var target) && target == handler);
            if (index >= 0) subscribers.RemoveAt(index);
        }
    }

    public void Publish(object sender, T model)
    {
        EventHandler<T>[] handlers;
        lock (gate)
        {
            handlers = subscribers.Select(reference => reference.TryGetTarget(out var target) ? target : null)
                .OfType<EventHandler<T>>().ToArray();
            subscribers.RemoveAll(reference => !reference.TryGetTarget(out _));
        }
        foreach (var handler in handlers)
        {
            try { handler(sender, model); }
            catch (Exception exception) { PluginFailure.Publish(handler.Method.DeclaringType ?? typeof(T), "storage", exception); }
        }
    }
}

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using SkyCD.Plugin.Runtime.Storage;
using CblDatabase = Couchbase.Lite.Database;

namespace SkyCD.Core.Storage;

internal static class PluginCollectionNotifications<T>
{
    private static readonly ConditionalWeakTable<CblDatabase, ConcurrentDictionary<string, CollectionChangeSubscriptions<T>>> Collections = new();
    public static CollectionChangeSubscriptions<T> For(CblDatabase database, string key) =>
        Collections.GetOrCreateValue(database).GetOrAdd(key, _ => new());
}

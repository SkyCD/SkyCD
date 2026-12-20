using System;
using System.Threading;
using Couchbase.Lite;
using SkyCD.Database.CouchbaseLite;

namespace SkyCD.Documents.Repository;

/// <summary>Persists catalog mutation history in the working database, independently of catalog collection lifetime.</summary>
public static class CatalogActionLog
{
    public const string CollectionName = "catalog_action_log";

    private static readonly AsyncLocal<string?> CurrentPlugin = new();

    public static IDisposable BeginPluginAction(string pluginId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        var previous = CurrentPlugin.Value;
        CurrentPlugin.Value = pluginId;
        return new PluginAction(previous);
    }

    internal static void Initialize(Collection source) => DatabaseGate.Run(source.Database, () =>
    {
        _ = source.Database.GetCollection(CollectionName, Collection.DefaultScopeName)
            ?? source.Database.CreateCollection(CollectionName, Collection.DefaultScopeName);
    });

    internal static void Mutate(Collection source, string id, Action mutation)
    {
        DatabaseGate.InBatch(source.Database, () =>
        {
            using var previous = source.GetDocument(id);
            var before = previous?.ToJSON();
            mutation();
            using var current = source.GetDocument(id);
            var after = current?.ToJSON();
            if (string.Equals(before, after, StringComparison.Ordinal))
            {
                return;
            }

            var log = source.Database.GetCollection(CollectionName, Collection.DefaultScopeName)!;
            var actionId = Guid.NewGuid().ToString("N");
            using var entry = new MutableDocument(actionId);
            entry.SetString("id", actionId);
            entry.SetString("catalog_collection", source.Name);
            entry.SetString("item_id", id);
            entry.SetDate("timestamp", DateTimeOffset.UtcNow);
            entry.SetString("actor_kind", CurrentPlugin.Value is null ? "host" : "plugin");
            entry.SetString("actor_id", CurrentPlugin.Value ?? Environment.UserName);
            entry.SetString("operation", before is null ? "insert" : after is null ? "delete" : "update");
            entry.SetString("before", before);
            entry.SetString("after", after);
            log.Save(entry);
        });
    }

    private sealed class PluginAction(string? previous) : IDisposable
    {
        public void Dispose() => CurrentPlugin.Value = previous;
    }
}

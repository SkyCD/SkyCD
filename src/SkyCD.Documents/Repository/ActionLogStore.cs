using System;
using System.Threading;
using System.Text.Json;
using SkyCD.SDK.Models;
using Couchbase.Lite;
using SkyCD.Database.CouchbaseLite;

namespace SkyCD.Documents.Repository;

/// <summary>Persists model mutation history in the working database, independently of catalog collection lifetime.</summary>
public static class ActionLogStore
{
    public const string CollectionName = "action_log";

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

    internal static void Mutate(Collection source, Type modelType, string id, Action mutation,
        ActionLogOperation existingAction = ActionLogOperation.Updated)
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
            IActionLogItem action = new ActionLogItem(actionId, modelType, id, DateTime.UtcNow,
                CurrentPlugin.Value, before is null ? ActionLogOperation.Created :
                    after is null ? ActionLogOperation.Deleted : existingAction, source.Name);
            using var entry = new MutableDocument(actionId);
            entry.SetJSON(JsonSerializer.Serialize(action));
            log.Save(entry);
        });
    }

    private sealed class PluginAction(string? previous) : IDisposable
    {
        public void Dispose() => CurrentPlugin.Value = previous;
    }
}

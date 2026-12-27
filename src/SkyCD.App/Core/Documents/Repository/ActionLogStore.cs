using System;
using System.Threading;
using System.Text.Json;
using SkyCD.SDK.Database.ActionLog;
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

    internal static void Initialize(Collection source) => _ = Open(source.Database);

    public static Collection Open(Couchbase.Lite.Database database) => DatabaseGate.Run(database, () =>
        database.GetCollection(CollectionName, Collection.DefaultScopeName)
            ?? database.CreateCollection(CollectionName, Collection.DefaultScopeName));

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
            var actionId = Guid.NewGuid();
            var action = new ActionLogItem
            {
                Id = actionId,
                ModelTypeName = modelType.AssemblyQualifiedName ?? throw new ArgumentException("The model type must have an assembly identity."),
                ItemId = id,
                Date = DateTimeOffset.UtcNow,
                PluginId = CurrentPlugin.Value,
                Operation = before is null ? ActionLogOperation.Created :
                    after is null ? ActionLogOperation.Deleted : existingAction,
                CollectionName = source.Name
            };
            using var entry = new MutableDocument(actionId.ToString("N"));
            entry.SetJSON(JsonSerializer.Serialize(action));
            log.Save(entry);
        });
    }

    private sealed class PluginAction(string? previous) : IDisposable
    {
        public void Dispose() => CurrentPlugin.Value = previous;
    }
}

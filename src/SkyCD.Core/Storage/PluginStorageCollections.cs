using System;
using System.Collections.Generic;
using System.Linq;
using Couchbase.Lite;
using Couchbase.Lite.Query;
using SkyCD.Couchbase;
using SkyCD.SDK.Capabilities.Storage;
using CblCollection = Couchbase.Lite.Collection;
using CblDatabase = Couchbase.Lite.Database;

namespace SkyCD.Core.Storage;

/// <summary>
/// Shared collection plumbing for plugin storage so the catalog-scoped and application-scoped APIs open
/// identically structured, per-plugin namespaced collections over a host-managed Couchbase database.
/// </summary>
public static class PluginStorageCollections
{
    private const string IdField = "Id";
    private const string TemporaryScope = "plugin-temporary";

    /// <summary>Gets or creates the namespaced collection for one plugin and hands back its neutral view.</summary>
    public static IPluginCollection Open(string pluginId, CblDatabase database, string name)
    {
        var collectionName = Namespaced(pluginId, name);
        var collection = database.GetCollection(collectionName, CblCollection.DefaultScopeName)
                         ?? database.CreateCollection(collectionName, CblCollection.DefaultScopeName);
        return new PluginCollection(name, collection);
    }

    internal static IPluginTemporaryCollection CreateTemporary(CblDatabase database, string name)
    {
        var collection = DatabaseGate.Run(database,
            () => database.CreateCollection($"operation-{Guid.NewGuid():N}", TemporaryScope));
        return new TemporaryPluginCollection(name, collection, database, collection.Name);
    }

    private sealed class TemporaryPluginCollection(string name, CblCollection collection, CblDatabase database,
        string collectionName)
        : PluginCollection(name, collection), IPluginTemporaryCollection
    {
        private bool disposed;

        public void Dispose()
        {
            DatabaseGate.Run(database, () =>
            {
                if (!disposed)
                {
                    database.DeleteCollection(collectionName, TemporaryScope);
                    disposed = true;
                }
            });
        }
    }

    private static string Namespaced(string pluginId, string name)
    {
        // Collection names accept letters, digits, '-' and '_'; fold everything else to keep the id stable.
        var combined = new string((pluginId + "-" + name)
            .Select(static character => char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : '-')
            .ToArray());
        return "plugin-" + combined;
    }

    private class PluginCollection(string name, CblCollection collection) : IPluginCollection
    {
        public string Name { get; } = name;

        public PluginDocumentRecord? Get(string id)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            using var document = collection.GetDocument(id);
            return document is null ? null : new PluginDocumentRecord(id, ToFields(document.ToDictionary()));
        }

        public IReadOnlyList<PluginDocumentRecord> GetAll()
        {
            using var query = QueryBuilder
                .Select(SelectResult.All())
                .From(DataSource.Collection(collection));
            return DatabaseGate.Run(collection.Database, () =>
            {
                using var results = query.Execute();
                var records = new List<PluginDocumentRecord>();
                foreach (var row in results)
                {
                    var dictionary = row.GetDictionary(collection.Name);
                    if (dictionary is null)
                    {
                        continue;
                    }

                    var fields = ToFields(dictionary.ToDictionary());
                    if (!fields.TryGetValue(IdField, out var id) || string.IsNullOrWhiteSpace(id?.ToString()))
                    {
                        continue;
                    }

                    records.Add(new PluginDocumentRecord(id!.ToString()!, fields));
                }

                return records;
            });
        }

        public void Upsert(string id, IReadOnlyDictionary<string, object?> fields)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentNullException.ThrowIfNull(fields);
            using var document = new MutableDocument(id);
            document.SetString(IdField, id);
            foreach (var (key, value) in fields)
            {
                if (value is not null && !string.Equals(key, IdField, StringComparison.Ordinal))
                {
                    document.SetValue(key, value);
                }
            }

            collection.Save(document);
        }

        public void Delete(string id)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            using var document = collection.GetDocument(id);
            if (document is not null)
            {
                collection.Delete(document);
            }
        }

        private static IReadOnlyDictionary<string, object?> ToFields(IReadOnlyDictionary<string, object?> source) =>
            source.ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value,
                StringComparer.Ordinal);
    }
}

using System;
using System.Security.Cryptography;
using System.Text;
using Couchbase.Lite;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Repositories;
using CblCollection = Couchbase.Lite.Collection;
using CblDatabase = Couchbase.Lite.Database;

namespace SkyCD.Core.Storage;

/// <summary>
/// Collection plumbing for per-plugin storage over the host application database.
/// </summary>
public static class PluginStorageCollections
{
    internal const string ConfigurationCollectionName = "plugin-configurations";
    internal const string TemporaryScope = "plugin-temporary";

    internal static CblCollection OpenOrCreate(CblDatabase database, string collectionName, string? scope = null)
    {
        scope ??= CblCollection.DefaultScopeName;
        return DatabaseGate.Run(database, () =>
            database.GetCollection(collectionName, scope)
            ?? database.CreateCollection(collectionName, scope));
    }

    internal static CblCollection OpenPluginCollection<TId>(string pluginId, CblDatabase database, string name)
        where TId : notnull
    {
        var collectionName = Namespaced(pluginId, name);
        var collection = OpenOrCreate(database, collectionName);
        var metadata = OpenOrCreate(database, "plugin-collection-metadata");
        DatabaseGate.Run(database, () =>
        {
            var typeName = typeof(TId).FullName + ", " + typeof(TId).Assembly.GetName().Name;
            using var document = metadata.GetDocument(collectionName);
            if (document is not null)
            {
                if (!string.Equals(document.GetString("idType"), typeName, StringComparison.Ordinal))
                    throw new InvalidOperationException("The collection already uses a different identifier type.");
                return;
            }
            if (collection.Count > 0 && typeof(TId) != typeof(string))
                throw new InvalidOperationException("A legacy collection uses string identifiers.");
            using var record = new MutableDocument(collectionName);
            record.SetString("idType", typeName);
            metadata.Save(record);
        });
        return collection;
    }

    internal static CblCollection CreateTemporaryCollection(CblDatabase database, out string collectionName)
    {
        collectionName = $"operation-{Guid.NewGuid():N}";
        return OpenOrCreate(database, collectionName, TemporaryScope);
    }

    internal static void DeleteTemporaryCollection(CblDatabase database, string collectionName) =>
        DatabaseGate.Run(database, () => database.DeleteCollection(collectionName, TemporaryScope));

    internal static PluginConfigurationRepository CreateConfigurationRepository(CblDatabase database)
    {
        var repository = new PluginConfigurationRepository();
        repository.Initialize(typeof(PluginConfigurationDocument), ConfigurationCollectionName,
            OpenOrCreate(database, ConfigurationCollectionName));
        return repository;
    }

    internal static string Namespaced(string pluginId, string name) =>
        $"plugin-{StorageKey(pluginId)}-{StorageKey(name)}";

    private static string StorageKey(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value.ToUpperInvariant())));
}

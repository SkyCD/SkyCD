using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Couchbase.Lite;
using CblDatabase = Couchbase.Lite.Database;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Attributes;
using SkyCD.Documents;

namespace SkyCD.Core.Catalog;

internal static class CatalogCollectionNames
{
    private static readonly HashSet<Type> CatalogDocumentTypes =
    [
        typeof(CatalogDocument), typeof(TagDocument), typeof(CatalogPropertiesDocument),
        typeof(VirtualCollectionDocument), typeof(CaptureMetadataQueueDocument), typeof(CatalogWorkingStateDocument)
    ];

    public static IReadOnlyList<string> OwnedNames { get; } = CatalogDocumentTypes.Select(type =>
        type.GetCustomAttribute<CouchbaseDocument>()!.CollectionName).ToArray();

    public static Func<Type, string, string> ForCatalog(string prefix) => (type, name) =>
        CatalogDocumentTypes.Contains(type) ? Prefix(prefix, name) : name;

    public static string Prefix(string prefix, string name) => $"{prefix}_{name}";

    public static string Sibling(string catalogCollection, Type type, string name)
    {
        const string catalogSuffix = "_catalog";
        return CatalogDocumentTypes.Contains(type) && catalogCollection.EndsWith(catalogSuffix, StringComparison.Ordinal)
            ? Prefix(catalogCollection[..^catalogSuffix.Length], name)
            : name;
    }

    public static void DeleteTemporary(CblDatabase database, string prefix) => DatabaseGate.Run(database, () =>
    {
        foreach (var name in OwnedNames)
        {
            var collectionName = Prefix(prefix, name);
            if (database.GetCollection(collectionName, Collection.DefaultScopeName) is not null)
            {
                database.DeleteCollection(collectionName, Collection.DefaultScopeName);
            }
        }
    });
}

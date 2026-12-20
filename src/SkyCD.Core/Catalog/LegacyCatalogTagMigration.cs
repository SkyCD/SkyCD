using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;

namespace SkyCD.Core.Catalog;

/// <summary>Converts legacy host-owned tag storage into ordinary catalog properties even when the Tags plugin is absent.</summary>
internal static class LegacyCatalogTagMigration
{
    internal const string DefinitionsKey = "skycd.tag_definitions";
    internal const string AssignmentsKey = "skycd.catalog_tag_ids";
    internal const string LegacyDefinitionsKey = "tagDefinitions";
    internal const string LegacyAssignmentsKey = "Tags";

    internal static void MigrateImported(PropertiesCollection properties, IReadOnlyList<CatalogDocument> items)
    {
        if (properties.TryGetValue(LegacyDefinitionsKey, out var definitions) && MergeDefinitions(properties, definitions))
        {
            properties.Remove(LegacyDefinitionsKey);
        }
        foreach (var item in items)
        {
            MigrateAssignments(item.Properties);
        }
    }

    internal static void MigrateWorkingCatalog(CatalogDocumentRepository items, CatalogPropertiesDocumentRepository properties)
    {
        var database = items.Collection.Database;
        var name = CatalogCollectionNames.Sibling(items.Collection.Name, typeof(TagDocument), "tags");
        var collection = database.GetCollection(name, Couchbase.Lite.Collection.DefaultScopeName);
        if (collection is null) return;
        var legacy = new LegacyTagDocumentRepository();
        legacy.Initialize(typeof(TagDocument), name, collection);
        DatabaseGate.InBatch(database, () =>
        {
            var definitions = legacy.GetAll();
            var catalogProperties = properties.ReadProperties();
            var migratedDefinitions = definitions.Count == 0 || MergeDefinitions(catalogProperties,
                definitions.Select(tag => new Dictionary<string, object?>
                {
                    ["id"] = tag.Id,
                    ["name"] = tag.Name
                }).ToList());
            if (definitions.Count > 0 && migratedDefinitions) properties.Replace(catalogProperties);
            foreach (var item in items.GetAll())
            {
                var replacement = new PropertiesCollection(item.Properties);
                if (MigrateAssignments(replacement)) items.Save(item.Id, item.WithProperties(replacement));
            }
            if (migratedDefinitions)
            {
                foreach (var definition in definitions) legacy.Delete(definition.Id);
            }
        });
        items.InvalidateSnapshot();
    }

    private static bool MergeDefinitions(PropertiesCollection properties, object? legacy)
    {
        if (!properties.TryGetValue(DefinitionsKey, out var current))
        {
            properties[DefinitionsKey] = legacy;
            return true;
        }
        if (CatalogItemProjection.NormalizeStorageContainers(current, 0) is not IEnumerable<object?> currentRows ||
            CatalogItemProjection.NormalizeStorageContainers(legacy, 0) is not IEnumerable<object?> legacyRows)
        {
            return false;
        }
        var definitions = new List<object?>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in currentRows.Concat(legacyRows))
        {
            if (row is not IReadOnlyDictionary<string, object?> definition ||
                !definition.TryGetValue("id", out var rawId) || rawId is not string id) return false;
            if (ids.Add(id)) definitions.Add(row);
        }
        properties[DefinitionsKey] = definitions;
        return true;
    }

    internal static void ClearLegacyDefinitions(LegacyTagDocumentRepository repository)
    {
        foreach (var tag in repository.GetAll()) repository.Delete(tag.Id);
    }

    private static bool MigrateAssignments(PropertiesCollection properties)
    {
        if (properties.ContainsKey(AssignmentsKey) ||
            !properties.TryGetValue(LegacyAssignmentsKey, out var assignments) ||
            assignments is string || assignments is not System.Collections.IEnumerable) return false;
        properties.Remove(LegacyAssignmentsKey);
        properties[AssignmentsKey] = assignments;
        return true;
    }
}

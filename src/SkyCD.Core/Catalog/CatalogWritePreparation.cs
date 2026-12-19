using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using DocumentProperties = SkyCD.Documents.Collections.PropertiesCollection;
using SdkProperties = SkyCD.SDK.Properties.PropertiesCollection;
using SkyCD.SDK.Models;

namespace SkyCD.Core.Catalog;

internal static class CatalogWritePreparation
{
    internal static List<Dictionary<string, object?>> BuildRows(
        IReadOnlyList<CatalogDocument> documents, bool forExport)
    {
        var rows = CatalogSaveSnapshot.BuildRows(documents);
        if (forExport)
        {
            foreach (var row in rows)
            {
                if (row["properties"] is Dictionary<string, object?> properties &&
                    properties.TryGetValue(KnownPropertyKeys.LastWriteTime, out var modified) && modified is not null)
                {
                    row["modified"] = modified;
                }
            }
        }

        return rows;
    }

    internal static async Task<IReadOnlyList<FileFormatDataLossItem>> AssessAsync(
        FileFormatManager formats, string formatId, string path, IReadOnlyList<CatalogDocument> documents,
        List<Dictionary<string, object?>> rows, IReadOnlyList<FileFormatDataLossItem> lossScopeItems,
        CancellationToken cancellationToken,
        DocumentProperties? catalogProperties = null, IReadOnlySet<string>? secretNames = null,
        IReadOnlyList<TagDocument>? tagDefinitions = null)
    {
        var records = documents.Select((document, index) => CatalogItemProjection.Read(document,
            serializeTypedProperties: true) with
        {
            Path = rows[index].GetValueOrDefault("path") as string
        });
        var properties = BuildProperties(tagDefinitions, catalogProperties is null
            ? null
            : CatalogPropertiesProjection.ReadForAssessment(catalogProperties, secretNames));
        var fileName = Path.GetFileName(path);
        var loss = await formats.AssessDataLossAsync(formatId, fileName,
            new CatalogItemCollection(records, properties, fileName, formatId), lossScopeItems, cancellationToken).ConfigureAwait(false);
        return CatalogPropertiesProjection.AddMalformedTypedPropertyLoss(
            AddMalformedTypedPropertyLoss(loss, documents), catalogProperties);
    }

    internal static IReadOnlyList<FileFormatDataLossItem> TypedPropertyLoss(IEnumerable<CatalogDocument> documents,
        DocumentProperties? catalogProperties = null) =>
        CatalogPropertiesProjection.AddMalformedTypedPropertyLoss(
            AddMalformedTypedPropertyLoss([], documents), catalogProperties);

    internal static IReadOnlyList<FileFormatDataLossItem> AddMalformedTypedPropertyLoss(
        IReadOnlyList<FileFormatDataLossItem> items, IEnumerable<CatalogDocument> documents)
    {
        var counts = new Dictionary<string, (int Count, string? Sample)>(StringComparer.Ordinal);
        foreach (var document in documents)
        {
            foreach (var key in document.Properties.MalformedTypedPropertyKeys)
            {
                var current = counts.GetValueOrDefault(key);
                counts[key] = (current.Count + 1, current.Sample ?? document.Name);
            }
        }

        if (counts.Count == 0)
        {
            return items;
        }

        var assessed = items.Select(item => (item.Category, item.Name)).ToHashSet();
        var result = new List<FileFormatDataLossItem>(items);
        foreach (var (key, entry) in counts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var name = FileFormatDataLossFields.PropertyKeyPrefix + key;
            if (assessed.Add((FileFormatDataLossCategories.Entries, name)))
            {
                result.Add(new FileFormatDataLossItem(FileFormatDataLossCategories.Entries, name,
                    entry.Count, entry.Sample));
            }
        }

        return result;
    }

    internal static SdkProperties BuildProperties(
        IReadOnlyList<TagDocument>? tagDefinitions,
        IReadOnlyDictionary<string, object?>? catalogProperties = null)
    {
        var properties = catalogProperties is null
            ? new SdkProperties()
            : new SdkProperties(catalogProperties);
        if (tagDefinitions is { Count: > 0 })
        {
            properties[CatalogScopeDataService.TagDefinitionsName] = tagDefinitions.Select(static tag => new { tag.Id, tag.Name }).ToArray();
        }

        return properties;
    }

    internal static CatalogFileOutput BuildOutput(
        IReadOnlyList<CatalogDocument> documents, List<Dictionary<string, object?>> rows,
        IReadOnlyList<TagDocument>? tagDefinitions, DocumentProperties? catalogProperties = null)
    {
        var records = documents.Select((document, index) => ProjectOutput(document, rows[index]));
        var properties = BuildProperties(tagDefinitions, catalogProperties is null
            ? null
            : CatalogPropertiesProjection.ProjectForOutput(catalogProperties));
        return new CatalogFileOutput(records, properties);
    }

    internal static CatalogItem ProjectOutput(CatalogDocument document, Dictionary<string, object?> row)
    {
        var properties = (Dictionary<string, object?>)row["properties"]!;
        properties = CatalogItemProjection.SerializeTypedPropertiesForStorage(document, properties);
        return CatalogItemProjection.Project(document, properties) with
        {
            Path = row.GetValueOrDefault("path") as string,
            ParentId = row["parentId"] as string,
            ChildrenCount = (long)row["childrenCount"]!
        };
    }
}

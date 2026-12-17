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
        CancellationToken cancellationToken)
    {
        var records = documents.Select((document, index) => CatalogRecordProjection.Read(document) with
        {
            Path = rows[index].GetValueOrDefault("path") as string
        });
        return await formats.AssessDataLossAsync(formatId, Path.GetFileName(path),
            new CatalogRecordCollection(records), lossScopeItems, cancellationToken).ConfigureAwait(false);
    }

    internal static Dictionary<string, object?> BuildMetadata(
        IReadOnlyList<TagDocument>? tagDefinitions, IReadOnlyList<LocationDocument>? locationDefinitions)
    {
        var metadata = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (tagDefinitions is { Count: > 0 })
        {
            metadata[CatalogScopeDataService.TagDefinitionsName] = tagDefinitions.Select(static tag => new { tag.Id, tag.Name }).ToArray();
        }

        if (locationDefinitions is not null)
        {
            metadata[CatalogScopeDataService.LocationDefinitionsName] = locationDefinitions;
        }

        return metadata;
    }

    internal static CatalogFileOutput BuildOutput(
        IReadOnlyList<CatalogDocument> documents, List<Dictionary<string, object?>> rows,
        IReadOnlyList<TagDocument>? tagDefinitions, IReadOnlyList<LocationDocument>? locationDefinitions)
    {
        var locationsById = locationDefinitions?.ToDictionary(static location => location.Id, StringComparer.Ordinal);
        var records = documents.Select((document, index) => ProjectOutput(document, rows[index], locationsById));
        var metadata = BuildMetadata(tagDefinitions, locationDefinitions);
        return new CatalogFileOutput(records, metadata.Count == 0 ? null : metadata);
    }

    internal static CatalogRecord ProjectOutput(CatalogDocument document, Dictionary<string, object?> row,
        IReadOnlyDictionary<string, LocationDocument>? locationsById)
    {
        var properties = (Dictionary<string, object?>)row["properties"]!;
        if (CatalogLocationService.TryReadDirectLocationId(document, out var id))
        {
            var location = locationsById?.GetValueOrDefault(id);
            properties = new Dictionary<string, object?>(properties, StringComparer.Ordinal)
            {
                [KnownPropertyKeys.ItemLocation] = location is not null
                ? CatalogLocationService.ToItemLocation(location)
                : (document.Properties.GetValueOrDefault(KnownPropertyKeys.ItemLocation) as ItemLocation) ?? new ItemLocation { SourceId = id }
            };
            properties.Remove(CatalogLocationService.LegacyLocationPropertyKey);
        }

        return CatalogRecordProjection.Project(document, properties) with
        {
            Path = row.GetValueOrDefault("path") as string,
            ParentId = row["parentId"] as string,
            ChildrenCount = (long)row["childrenCount"]!
        };
    }
}

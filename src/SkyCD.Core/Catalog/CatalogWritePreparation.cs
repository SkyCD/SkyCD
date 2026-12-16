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
            records.ToAsyncEnumerable(), lossScopeItems, cancellationToken).ConfigureAwait(false);
    }

    private static Dictionary<string, object?> BuildMetadata(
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

    internal static CatalogFileOutput BuildStandaloneOutput(
        IReadOnlyList<CatalogDocument> documents,
        IReadOnlyDictionary<string, CatalogDocument> sourceById,
        IReadOnlyList<TagDocument>? tagDefinitions, IReadOnlyList<LocationDocument>? locationDefinitions)
    {
        var rows = CatalogSaveSnapshot.BuildStandaloneRows(documents);
        var output = BuildOutput(documents, rows, tagDefinitions, locationDefinitions);
        var includedIds = documents.Select(document => document.Id).ToHashSet(StringComparer.Ordinal);
        return output with
        {
            Records = output.Records.Select((record, index) =>
            {
                var parentId = documents[index].ParentId;
                return parentId is null || includedIds.Contains(parentId)
                    ? record
                    : record with { OmittedAncestors = CollectOmittedAncestors(parentId, sourceById) };
            })
        };
    }

    private static IReadOnlyList<CatalogRecordAncestor> CollectOmittedAncestors(
        string parentId, IReadOnlyDictionary<string, CatalogDocument> sourceById)
    {
        var ancestors = new Stack<CatalogRecordAncestor>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        string? currentId = parentId;
        while (currentId is not null)
        {
            if (!visited.Add(currentId) || !sourceById.TryGetValue(currentId, out var ancestor))
            {
                return [];
            }

            ancestors.Push(new(ancestor.Name, (CatalogRecordKind)ancestor.Type));
            currentId = ancestor.ParentId;
        }

        return ancestors.ToArray();
    }

    internal static CatalogFileOutput BuildOutput(
        IReadOnlyList<CatalogDocument> documents, List<Dictionary<string, object?>> rows,
        IReadOnlyList<TagDocument>? tagDefinitions, IReadOnlyList<LocationDocument>? locationDefinitions)
    {
        var locationsById = locationDefinitions?.ToDictionary(static location => location.Id, StringComparer.Ordinal);
        var records = documents.Select((document, index) =>
        {
            var row = rows[index];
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
        });
        var metadata = BuildMetadata(tagDefinitions, locationDefinitions);
        return new CatalogFileOutput(records, metadata.Count == 0 ? null : metadata);
    }
}

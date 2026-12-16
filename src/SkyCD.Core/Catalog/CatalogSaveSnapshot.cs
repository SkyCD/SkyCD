using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Core.Catalog;

/// <summary>
/// Builds the single catalog snapshot consumed by both the loss assessment and the write, so the
/// warning always describes exactly what the writer receives.
/// </summary>
public static class CatalogSaveSnapshot
{
    public static List<Dictionary<string, object?>> BuildStandaloneRows(
        IReadOnlyList<CatalogDocument> documents,
        IReadOnlyDictionary<string, CatalogDocument>? sourceById = null)
    {
        var rows = BuildRows(documents);
        var ids = documents.Select(document => document.Id).ToHashSet(StringComparer.Ordinal);
        var childCounts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var document in documents)
        {
            if (document.ParentId is { } parentId && document.Id != parentId)
            {
                childCounts[parentId] = childCounts.GetValueOrDefault(parentId) + 1;
            }
        }

        for (var index = 0; index < documents.Count; index++)
        {
            var document = documents[index];
            if (document.ParentId is { } parentId && !ids.Contains(parentId))
            {
                rows[index]["parentId"] = null;
                rows[index].Remove("path");
                if (sourceById is not null)
                {
                    rows[index]["sourceAncestors"] = ReadSourceAncestors(document, sourceById);
                }
            }

            // Archive files are expandable only when the standalone part has indexed children.
            if (document.Type == CatalogDocumentType.File)
            {
                rows[index]["childrenCount"] = childCounts.GetValueOrDefault(document.Id);
            }
        }

        return rows;
    }

    private static IReadOnlyList<CatalogAncestor> ReadSourceAncestors(CatalogDocument document,
        IReadOnlyDictionary<string, CatalogDocument> sourceById)
    {
        var ancestors = new List<CatalogAncestor>();
        var visited = new HashSet<string>(StringComparer.Ordinal) { document.Id };
        var parentId = document.ParentId;
        while (parentId is not null && visited.Add(parentId) && sourceById.TryGetValue(parentId, out var ancestor))
        {
            ancestors.Add(new CatalogAncestor(ancestor.Name, (CatalogRecordKind)ancestor.Type, ancestor.ParentId is null));
            parentId = ancestor.ParentId;
        }

        ancestors.Reverse();
        return ancestors.AsReadOnly();
    }

    public static List<Dictionary<string, object?>> BuildRows(
        IReadOnlyList<CatalogDocument> documents)
    {
        var rows = new List<Dictionary<string, object?>>(documents.Count);
        for (var index = 0; index < documents.Count; index++)
        {
            var document = documents[index];
            var properties = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (key, value) in document.Properties)
            {
                properties.TryAdd(key, value);
            }
            InternetSourceRefreshSettings.NormalizeEncryptedConnection(properties);

            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["id"] = document.Id,
                ["nodeId"] = document.Id,
                ["parentId"] = document.ParentId,
                ["name"] = document.Name,
                ["type"] = document.Type.ToString(),
                ["kind"] = document.Type.ToString().ToLowerInvariant(),
                ["size"] = document.Size,
                ["sizeBytes"] = document.Size,
                ["childrenCount"] = document.ChildrenCount,
                ["contentsState"] = document.ContentsState.ToString(),
                ["status"] = document.Status,
                ["properties"] = properties
            };

            if (properties.TryGetValue("Path", out var path) && path?.ToString() is { Length: > 0 } pathText)
            {
                row["path"] = pathText;
            }

            rows.Add(row);
        }

        return rows;
    }
}

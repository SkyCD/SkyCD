using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Core.Catalog;

/// <summary>
/// Builds the single catalog snapshot consumed by both the loss assessment and the write, so the
/// warning always describes exactly what the writer receives.
/// </summary>
public static class CatalogSaveSnapshot
{
    internal const string OmittedParentFolders = "omittedParentFolders";

    internal static List<Dictionary<string, object?>> BuildStandaloneRows(
        IReadOnlyList<CatalogDocument> documents, out FileFormatDataLossItem? hierarchyLoss)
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

        var detachedCount = 0;
        for (var index = 0; index < documents.Count; index++)
        {
            var document = documents[index];
            if (document.ParentId is { } parentId && !ids.Contains(parentId))
            {
                detachedCount++;
                rows[index]["parentId"] = null;
                rows[index].Remove("path");
            }

            // Archive files are expandable only when the standalone part has indexed children.
            if (document.Type == CatalogDocumentType.File)
            {
                rows[index]["childrenCount"] = childCounts.GetValueOrDefault(document.Id);
            }
        }

        hierarchyLoss = detachedCount == 0
            ? null
            : new FileFormatDataLossItem(FileFormatDataLossCategories.Entries, OmittedParentFolders, detachedCount);
        return rows;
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

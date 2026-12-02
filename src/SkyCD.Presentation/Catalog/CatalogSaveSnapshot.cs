using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Presentation.Catalog;

/// <summary>
/// Builds the single catalog snapshot consumed by both the loss assessment and the write, so the
/// warning always describes exactly what the writer receives.
/// </summary>
public static class CatalogSaveSnapshot
{
    public static List<Dictionary<string, object?>> BuildStandaloneRows(
        string formatId, IReadOnlyList<CatalogDocument> documents, IReadOnlyList<CatalogEntry> entries)
    {
        var rows = BuildRows(documents, entries);
        // Path-only legacy writers use the missing parent ID to recover the full catalog path.
        if (formatId.ToLowerInvariant() is "legacy-scd" or "legacy-scd-binary" or "legacy-cscd")
        {
            return rows;
        }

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
            }

            // Archive files are expandable only when the standalone part has indexed children.
            if (document.Type == CatalogDocumentType.File)
            {
                rows[index]["childrenCount"] = childCounts.GetValueOrDefault(document.Id);
            }
        }

        return rows;
    }

    public static List<Dictionary<string, object?>> BuildRows(
        IReadOnlyList<CatalogDocument> documents, IReadOnlyList<CatalogEntry>? entries = null)
    {
        var rows = new List<Dictionary<string, object?>>(documents.Count);
        var includedIds = entries is null ? null : documents.Select(static document => document.Id)
            .ToHashSet(StringComparer.Ordinal);
        for (var index = 0; index < documents.Count; index++)
        {
            var document = documents[index];
            var properties = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in document.Properties)
            {
                // Keep the first original key/value pair if a user confirms a collision warning.
                properties.TryAdd(key, value);
            }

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

            if (entries is not null && document.ParentId is { } parentId && !includedIds!.Contains(parentId))
            {
                row["path"] = entries[index].Path;
            }

            rows.Add(row);
        }

        return rows;
    }

    public static List<FileFormatDataLossEntry> BuildEntries(IReadOnlyList<CatalogDocument> documents)
    {
        var entries = new List<FileFormatDataLossEntry>(documents.Count);
        foreach (var document in documents)
        {
            var properties = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in document.Properties)
            {
                if (value is not null)
                {
                    properties.TryAdd(key, GetLossPropertyText(value));
                }
            }

            entries.Add(new FileFormatDataLossEntry(
                document.Id,
                document.ParentId,
                document.Name,
                document.Type.ToString(),
                document.Size,
                document.Status,
                properties));
        }

        return entries;
    }
    private static string? GetLossPropertyText(object value)
    {
        if (value is JsonElement { ValueKind: JsonValueKind.String } element)
        {
            try
            {
                return element.GetString();
            }
            catch (InvalidOperationException)
            {
                // Capture an unpaired surrogate's raw escape for assessment instead of failing before warning.
                return element.GetRawText();
            }
        }

        return value.ToString();
    }
}

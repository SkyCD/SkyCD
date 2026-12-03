using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;

namespace SkyCD.Presentation.Tags;

/// <summary>
/// Low-level persistence for the tag-id assignments stored in a catalog entry's <c>Tags</c> property.
/// Reads accept every representation written by importers, including legacy JSON array strings, and
/// writes keep the remaining catalog fields intact. Validation, ordering and merge policy stay with callers.
/// </summary>
internal static class CatalogTagStorage
{
    public const string TagsPropertyKey = "Tags";

    public static IReadOnlyList<string> ReadTagIds(CatalogDocument entry)
    {
        if (!entry.Properties.TryGetValue(TagsPropertyKey, out var raw) || raw is null)
        {
            return [];
        }

        if (raw is IEnumerable<string> ids)
        {
            return NormalizeIds(ids);
        }

        if (raw is string serialized && TryReadSerializedIds(serialized, out var serializedIds))
        {
            return NormalizeIds(serializedIds);
        }

        if (raw is string)
        {
            return [];
        }

        if (raw is System.Collections.IEnumerable values)
        {
            return NormalizeIds(values.Cast<object?>()
                .Select(value => Convert.ToString(value, CultureInfo.InvariantCulture)));
        }

        return [];
    }

    public static bool HasTag(CatalogDocument entry, string tagId) =>
        ReadTagIds(entry).Contains(tagId, StringComparer.Ordinal);

    /// <summary>
    /// Replaces the entry's tag assignments while preserving every other catalog field.
    /// Entries that no longer exist are ignored, matching the write-through behavior of tag edits.
    /// </summary>
    public static void WriteTagIds(CatalogDocumentRepository repository, string entryId, IReadOnlyList<string> tagIds)
    {
        var entry = repository.Get(entryId);
        if (entry is null)
        {
            return;
        }

        repository.Save(entry.Id, new CatalogDocument
        {
            Id = entry.Id,
            Name = entry.Name,
            ParentId = entry.ParentId,
            Type = entry.Type,
            Size = entry.Size,
            ChildrenCount = entry.ChildrenCount,
            ContentsState = entry.ContentsState,
            Status = entry.Status,
            UnresolvedAscdStatus = entry.UnresolvedAscdStatus,
            Properties = new PropertiesCollection(entry.Properties)
            {
                [TagsPropertyKey] = tagIds.ToList()
            }
        });
    }

    private static bool TryReadSerializedIds(string value, out IReadOnlyList<string?> ids)
    {
        try
        {
            using var document = JsonDocument.Parse(value);
            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                ids = document.RootElement.EnumerateArray()
                    .Select(static item => item.ValueKind == JsonValueKind.String
                        ? item.GetString()
                        : item.GetRawText())
                    .ToArray();
                return true;
            }
        }
        catch (JsonException)
        {
            // Legacy imports could persist arrays as JSON text in the Tags property.
        }

        ids = [];
        return false;
    }

    private static IReadOnlyList<string> NormalizeIds(IEnumerable<string?> ids)
    {
        return ids
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
    }
}

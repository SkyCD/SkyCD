using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Core.Catalog;

// Metadata belongs to the format that produced it; it must not become a visible catalog entry.
internal sealed class CatalogFormatMetadata(string formatId, IReadOnlyDictionary<string, JsonElement> sections)
{
    private static readonly HashSet<string> HostSections = new(StringComparer.Ordinal)
    {
        "nodes", "items", "entries", "catalogScope", "importSummary",
        CatalogScopeDataService.TagDefinitionsName
    };

    internal static CatalogFormatMetadata Capture(object? payload, string formatId)
    {
        var sections = payload is CatalogFileImport import
            ? import.Sections.Where(pair => !HostSections.Contains(pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value.Clone(), StringComparer.Ordinal)
            : new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        return new CatalogFormatMetadata(formatId, sections);
    }

    internal bool Contains(string name) => sections.ContainsKey(name);

    internal IReadOnlyDictionary<string, JsonElement> Sections => sections;

    internal bool AppliesTo(string destinationFormat) =>
        string.Equals(formatId, destinationFormat, StringComparison.OrdinalIgnoreCase);

    internal IReadOnlyDictionary<string, object?>? Merge(string destinationFormat,
        IReadOnlyDictionary<string, object?>? destinationMetadata)
    {
        if (!AppliesTo(destinationFormat) || sections.Count == 0) return destinationMetadata;
        var merged = destinationMetadata is null
            ? new Dictionary<string, object?>(StringComparer.Ordinal)
            : new Dictionary<string, object?>(destinationMetadata, StringComparer.Ordinal);
        foreach (var (key, value) in sections)
        {
            merged.TryAdd(key, value);
        }
        return merged;
    }

    internal IReadOnlyList<FileFormatDataLossItem> GetLoss(string destinationFormat) =>
        AppliesTo(destinationFormat) ? [] : sections.Select(pair =>
            new FileFormatDataLossItem("catalogMetadata", pair.Key, 1)).ToArray();
}

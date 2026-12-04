using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Cli.Console;

internal static class NativeJsonCatalogPayload
{
    public static object NormalizeForOutput(object payload, string outputFormatId,
        ICollection<FileFormatDataLossItem> catalogScopeItems)
    {
        if (payload is not JsonElement { ValueKind: JsonValueKind.Object } json ||
            !json.TryGetProperty("nodes", out var nodes) || nodes.ValueKind != JsonValueKind.Array)
        {
            return payload;
        }

        if (string.Equals(outputFormatId, "skycd-json", StringComparison.OrdinalIgnoreCase))
        {
            return payload;
        }

        ReportDefinitionsLoss(json, "tagDefinitions", catalogScopeItems);
        ReportDefinitionsLoss(json, "locationDefinitions", catalogScopeItems);
        return outputFormatId.Equals("legacy-ascd", StringComparison.OrdinalIgnoreCase)
            ? nodes
            : nodes.EnumerateArray()
                .Select(static node => node.EnumerateObject().ToDictionary(
                    static property => property.Name,
                    static property => (object?)property.Value.Clone(),
                    StringComparer.OrdinalIgnoreCase))
                .ToList();
    }

    private static void ReportDefinitionsLoss(JsonElement json, string name, ICollection<FileFormatDataLossItem> catalogScopeItems)
    {
        if (json.TryGetProperty(name, out var definitions) && definitions.ValueKind == JsonValueKind.Array &&
            definitions.GetArrayLength() > 0)
        {
            var sample = definitions.EnumerateArray()
                .Where(static tag => tag.ValueKind == JsonValueKind.Object &&
                    tag.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                .Select(static tag => tag.GetProperty("name").GetString())
                .Where(static name => !string.IsNullOrWhiteSpace(name))
                .Take(3)
                .ToArray();
            catalogScopeItems.Add(new FileFormatDataLossItem(
                "catalogMetadata",
                name,
                definitions.GetArrayLength(),
                sample.Length == 0 ? null : string.Join(", ", sample)));
        }
    }

    public static bool HasCatalogRows(JsonElement payload)
    {
        var requiresPath = false;
        if (payload.ValueKind == JsonValueKind.Object)
        {
            if (payload.TryGetProperty("nodes", out var nodes))
            {
                payload = nodes;
            }
            else if (payload.TryGetProperty("items", out var items))
            {
                payload = items;
            }
            else if (payload.TryGetProperty("entries", out var entries))
            {
                payload = entries;
                requiresPath = true;
            }
        }

        if (payload.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var row in payload.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object ||
                (requiresPath && (!row.TryGetProperty("path", out var path) ||
                                  path.ValueKind != JsonValueKind.String ||
                                  string.IsNullOrWhiteSpace(path.GetString()))))
            {
                return false;
            }
        }

        return true;
    }
}

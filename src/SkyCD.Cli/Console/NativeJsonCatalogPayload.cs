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

        if (!string.Equals(outputFormatId, "skycd-json", StringComparison.OrdinalIgnoreCase) &&
            json.TryGetProperty("tagDefinitions", out var tags) && tags.ValueKind == JsonValueKind.Array &&
            tags.GetArrayLength() > 0)
        {
            var sample = tags.EnumerateArray()
                .Where(static tag => tag.ValueKind == JsonValueKind.Object &&
                    tag.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                .Select(static tag => tag.GetProperty("name").GetString())
                .Where(static name => !string.IsNullOrWhiteSpace(name))
                .Take(3)
                .ToArray();
            catalogScopeItems.Add(new FileFormatDataLossItem(
                "catalogMetadata",
                "tagDefinitions",
                tags.GetArrayLength(),
                sample.Length == 0 ? null : string.Join(", ", sample)));
        }

        if (string.Equals(outputFormatId, "skycd-json", StringComparison.OrdinalIgnoreCase))
        {
            return payload;
        }

        return nodes.EnumerateArray()
            .Select(static node => node.EnumerateObject().ToDictionary(
                static property => property.Name,
                static property => (object?)property.Value.Clone(),
                StringComparer.OrdinalIgnoreCase))
            .ToList();
    }
}

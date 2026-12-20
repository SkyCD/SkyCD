using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Core.Catalog;

internal static class CatalogPayloadMetadata
{
    private static readonly JsonSerializerOptions ScopeOptions = new() { PropertyNameCaseInsensitive = true };

    internal static List<FileFormatDataLossItem> GetUnrestoredScope(object? payload)
    {
        var scope = new List<FileFormatDataLossItem>();
        if (TryGetValue(payload, "catalogScope", out var summaries))
        {
            try
            {
                var items = summaries.Deserialize<FileFormatDataLossItem[]>(ScopeOptions) ?? [];
                scope.AddRange(items.Where(item =>
                    item.Name != LegacyCatalogTagMigration.LegacyDefinitionsKey ||
                    !TryGetValue(payload, item.Name, out _)));
            }
            catch (JsonException)
            {
                throw new InvalidCatalogPayloadException();
            }
        }

        return scope;
    }

    internal static bool TryGetValue(object? payload, string key, out JsonElement value)
    {
        if (payload is CatalogFileImport import)
        {
            return import.Sections.TryGetValue(key, out value);
        }

        if (payload is JsonElement { ValueKind: JsonValueKind.Object } json)
        {
            return json.TryGetProperty(key, out value);
        }

        if (payload is IReadOnlyDictionary<string, object?> fields &&
            fields.TryGetValue(key, out var field) && field is JsonElement element)
        {
            value = element;
            return true;
        }

        value = default;
        return false;
    }
}

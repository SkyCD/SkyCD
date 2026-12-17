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
                    (item.Name != CatalogScopeDataService.TagDefinitionsName &&
                     item.Name != CatalogScopeDataService.LocationDefinitionsName) ||
                    !TryGetValue(payload, item.Name, out _)));
            }
            catch (JsonException)
            {
                throw new InvalidCatalogPayloadException();
            }
        }

        IEnumerable<KeyValuePair<string, JsonElement>> fields = payload switch
        {
            CatalogFileImport import => import.Sections,
            JsonElement { ValueKind: JsonValueKind.Object } json => json.EnumerateObject()
                .Select(property => KeyValuePair.Create(property.Name, property.Value)),
            IReadOnlyDictionary<string, object?> values => values.Where(field => field.Value is JsonElement)
                .Select(field => KeyValuePair.Create(field.Key, (JsonElement)field.Value!)),
            _ => []
        };
        foreach (var (key, value) in fields)
        {
            if (key is "nodes" or "items" or "entries" or "catalogScope" or CatalogScopeDataService.TagDefinitionsName
                or CatalogScopeDataService.LocationDefinitionsName)
            {
                continue;
            }

            var count = value.ValueKind switch
            {
                JsonValueKind.Array => value.GetArrayLength(),
                JsonValueKind.Object => value.EnumerateObject().Count(),
                JsonValueKind.Null or JsonValueKind.Undefined => 0,
                JsonValueKind.String when string.IsNullOrWhiteSpace(value.GetString()) => 0,
                _ => 1
            };
            if (count > 0)
            {
                scope.Add(new FileFormatDataLossItem("catalogMetadata", key, count));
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

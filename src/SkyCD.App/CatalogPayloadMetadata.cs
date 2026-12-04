using System.Collections.Generic;
using System.Text.Json;

namespace SkyCD.App;

internal static class CatalogPayloadMetadata
{
    internal static bool TryGetValue(object? payload, string key, out JsonElement value)
    {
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

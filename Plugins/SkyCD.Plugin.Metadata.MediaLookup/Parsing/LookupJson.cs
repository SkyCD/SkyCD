using System;
using System.Linq;
using System.Text.Json;

namespace SkyCD.Plugin.Metadata.MediaLookup.Parsing;

internal static class LookupJson
{
    internal static string? Text(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var field) &&
        field.ValueKind == JsonValueKind.String ? field.GetString() : null;

    internal static bool Same(string? left, string? right) => !string.IsNullOrWhiteSpace(left) &&
        !string.IsNullOrWhiteSpace(right) && string.Equals(Normalize(left), Normalize(right),
            StringComparison.OrdinalIgnoreCase);

    internal static string Normalize(string value) => string.Join(' ',
        value.Normalize().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    internal static JsonElement[] CompleteResults(JsonElement root, string totalKey, string rowsKey) =>
        root.TryGetProperty(totalKey, out var count) && count.TryGetInt32(out var total) &&
        root.TryGetProperty(rowsKey, out var rows) && rows.ValueKind == JsonValueKind.Array &&
        total == rows.GetArrayLength() ? rows.EnumerateArray().ToArray() : [];
}

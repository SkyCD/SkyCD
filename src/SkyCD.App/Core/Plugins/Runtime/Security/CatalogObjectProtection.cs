using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Couchbase.Lite;
using SkyCD.Documents;

namespace SkyCD.Plugin.Runtime.Security;

internal static class CatalogObjectProtection
{
    internal static object? Transform(string name, object? value, Func<string, object?, object?> transform, int depth = 0,
        bool catalogScope = false)
    {
        if (depth >= 64 || GetFields(value, catalogScope) is not { } fields)
        {
            return value;
        }

        Dictionary<string, object?>? changed = null;
        foreach (var (key, field) in fields)
        {
            var path = $"{name}.{key}";
            var next = transform(path, field);
            if (ReferenceEquals(next, field))
            {
                next = Transform(path, field, transform, depth + 1, catalogScope);
            }
            if (!ReferenceEquals(next, field))
            {
                changed ??= new Dictionary<string, object?>(fields, StringComparer.Ordinal);
                changed[key] = next;
            }
        }

        return changed ?? value;
    }

    internal static object? RemoveFields(string name, object? value, Func<string, object?, bool> predicate, int depth = 0,
        bool catalogScope = false)
    {
        if (depth >= 64 || GetFields(value, catalogScope) is not { } fields)
        {
            return value;
        }

        var filtered = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, field) in fields)
        {
            var path = $"{name}.{key}";
            if (!predicate(path, field))
            {
                filtered.Add(key, RemoveFields(path, field, predicate, depth + 1, catalogScope));
            }
        }

        return filtered;
    }

    internal static bool MatchesField(string name, object? value, Func<string, object?, bool> predicate, int depth = 0,
        bool catalogScope = false) =>
        depth < 64 && GetFields(value, catalogScope)?.Any(field =>
            predicate($"{name}.{field.Key}", field.Value) ||
            MatchesField($"{name}.{field.Key}", field.Value, predicate, depth + 1, catalogScope)) == true;

    private static IReadOnlyDictionary<string, object?>? GetFields(object? value, bool catalogScope)
    {
        switch (value)
        {
            case JsonElement { ValueKind: JsonValueKind.Object } json:
                return JsonFields(json);
            case IDictionaryObject dictionary:
                return dictionary.Keys.ToDictionary(key => key, dictionary.GetValue, StringComparer.Ordinal);
            case IReadOnlyDictionary<string, object?> dictionary:
                return dictionary;
            default:
                var serialized = catalogScope
                    ? CatalogPropertyModelRegistry.TrySerializeCatalogModelValue(value, out var catalogSerialized) &&
                      catalogSerialized is IReadOnlyDictionary<string, object?> catalogFields
                        ? catalogFields
                        : null
                    : CatalogPropertyModelRegistry.TrySerializeModelValue(value, out var itemSerialized) &&
                      itemSerialized is IReadOnlyDictionary<string, object?> itemFields
                        ? itemFields
                        : null;
                return serialized;
        }
    }

    // A parsed object can repeat a member name, which ToDictionary rejects, so the map is built with the
    // same last-value-wins rule the deserializer applies.
    internal static Dictionary<string, object?> JsonFields(JsonElement json)
    {
        var fields = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var field in json.EnumerateObject())
        {
            fields[field.Name] = ReadJsonValue(field.Value);
        }

        return fields;
    }

    private static object? ReadJsonValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.String => value.GetString(),
        JsonValueKind.True or JsonValueKind.False => value.GetBoolean(),
        JsonValueKind.Number when value.TryGetInt64(out var integer) => integer,
        JsonValueKind.Number when value.TryGetUInt64(out var unsigned) => unsigned,
        JsonValueKind.Number => value.GetDouble(),
        JsonValueKind.Object => JsonFields(value),
        JsonValueKind.Array => value.EnumerateArray().Select(ReadJsonValue).ToList(),
        _ => value
    };
}

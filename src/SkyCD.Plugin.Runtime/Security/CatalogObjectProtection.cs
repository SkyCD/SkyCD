using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Couchbase.Lite;

namespace SkyCD.Plugin.Runtime.Security;

internal static class CatalogObjectProtection
{
    internal static object? Transform(string name, object? value, Func<string, object?, object?> transform)
    {
        if (GetFields(value) is not { } fields)
        {
            return value;
        }

        Dictionary<string, object?>? changed = null;
        foreach (var (key, field) in fields)
        {
            var next = transform($"{name}.{key}", field);
            if (!ReferenceEquals(next, field))
            {
                changed ??= new Dictionary<string, object?>(fields, StringComparer.Ordinal);
                changed[key] = next;
            }
        }

        return changed ?? value;
    }

    internal static bool MatchesField(string name, object? value, Func<string, object?, bool> predicate) =>
        GetFields(value)?.Any(field => predicate($"{name}.{field.Key}", field.Value)) == true;

    private static IReadOnlyDictionary<string, object?>? GetFields(object? value) => value switch
    {
        JsonElement { ValueKind: JsonValueKind.Object } json => json.EnumerateObject()
            .ToDictionary(field => field.Name, field => field.Value.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.String => (object?)field.Value.GetString(),
                _ => field.Value
            }, StringComparer.Ordinal),
        IDictionaryObject dictionary => dictionary.Keys.ToDictionary(key => key, dictionary.GetValue, StringComparer.Ordinal),
        IReadOnlyDictionary<string, object?> dictionary => dictionary,
        _ => null
    };
}

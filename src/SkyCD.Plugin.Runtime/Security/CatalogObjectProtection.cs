using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Couchbase.Lite;
using SkyCD.SDK.Properties;

namespace SkyCD.Plugin.Runtime.Security;

internal static class CatalogObjectProtection
{
    internal static bool IsDeclaredSecret(string path, IReadOnlySet<string> names) =>
        names.Contains(path) || (path.StartsWith(KnownPropertyKeys.LiveSourceConfiguration + ".", StringComparison.Ordinal) &&
            names.Contains(path[(KnownPropertyKeys.LiveSourceConfiguration.Length + 1)..]));

    internal static object? Transform(string name, object? value, Func<string, object?, object?> transform, int depth = 0)
    {
        if (depth >= 64 || GetFields(value) is not { } fields)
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
                next = Transform(path, field, transform, depth + 1);
            }
            if (!ReferenceEquals(next, field))
            {
                changed ??= new Dictionary<string, object?>(fields, StringComparer.Ordinal);
                changed[key] = next;
            }
        }

        return changed ?? value;
    }

    internal static object? RemoveFields(string name, object? value, Func<string, object?, bool> predicate, int depth = 0)
    {
        if (depth >= 64 || GetFields(value) is not { } fields)
        {
            return value;
        }

        var filtered = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, field) in fields)
        {
            var path = $"{name}.{key}";
            if (!predicate(path, field))
            {
                filtered.Add(key, RemoveFields(path, field, predicate, depth + 1));
            }
        }

        return filtered;
    }

    internal static bool MatchesField(string name, object? value, Func<string, object?, bool> predicate, int depth = 0) =>
        depth < 64 && GetFields(value)?.Any(field =>
            predicate($"{name}.{field.Key}", field.Value) ||
            MatchesField($"{name}.{field.Key}", field.Value, predicate, depth + 1)) == true;

    private static IReadOnlyDictionary<string, object?>? GetFields(object? value) => value switch
    {
        JsonElement { ValueKind: JsonValueKind.Object } json => JsonFields(json),
        IDictionaryObject dictionary => dictionary.Keys.ToDictionary(key => key, dictionary.GetValue, StringComparer.Ordinal),
        IReadOnlyDictionary<string, object?> dictionary => dictionary,
        _ => null
    };

    // A parsed object can repeat a member name, which ToDictionary rejects, so the map is built with the
    // same last-value-wins rule the deserializer applies.
    private static Dictionary<string, object?> JsonFields(JsonElement json)
    {
        var fields = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var field in json.EnumerateObject())
        {
            fields[field.Name] = field.Value.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.String => field.Value.GetString(),
                _ => field.Value
            };
        }

        return fields;
    }
}

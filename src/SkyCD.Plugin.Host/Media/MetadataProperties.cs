using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SkyCD.Plugin.Host.Media;

internal sealed class MetadataProperties(IEnumerable<KeyValuePair<string, object>>? initial)
{
    private Dictionary<string, object> values = new(initial ?? [], StringComparer.OrdinalIgnoreCase);

    internal Dictionary<string, object> Snapshot() => new(values, values.Comparer);

    internal void AcceptEdits(Dictionary<string, object> edited, Dictionary<string, string>? results = null)
    {
        if (results is not null)
        {
            foreach (var key in values.Keys)
                if (!edited.ContainsKey(key)) results.Remove(key);
            foreach (var (key, value) in edited)
                if (!string.IsNullOrWhiteSpace(key) && ToText(value) is { Length: > 0 } text &&
                    (!values.TryGetValue(key, out var previous) || !Equals(previous, value)))
                    results[key] = text;
        }

        values = new Dictionary<string, object>(edited, values.Comparer);
    }

    internal void Merge(IEnumerable<KeyValuePair<string, string>> facts)
    {
        foreach (var (key, value) in facts)
            if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value)) values.TryAdd(key, value);
    }

    internal static Dictionary<string, object> FromStrings(IEnumerable<KeyValuePair<string, string>> values) =>
        values.ToDictionary(pair => pair.Key, pair => (object)pair.Value, StringComparer.OrdinalIgnoreCase);

    internal static Dictionary<string, string> ToStrings(IEnumerable<KeyValuePair<string, object>> values)
    {
        var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in values)
            if (ToText(value) is { } text) strings[key] = text;
        return strings;
    }

    private static string? ToText(object value) => value switch
    {
        string text => text,
        long integer => integer.ToString(CultureInfo.InvariantCulture),
        double number => number.ToString(CultureInfo.InvariantCulture),
        bool boolean => boolean.ToString(CultureInfo.InvariantCulture),
        DateTimeOffset timestamp => timestamp.ToString("O", CultureInfo.InvariantCulture),
        _ => null
    };
}

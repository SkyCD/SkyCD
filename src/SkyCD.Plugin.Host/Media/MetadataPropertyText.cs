using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SkyCD.Plugin.Host.Media;

internal static class MetadataPropertyText
{
    internal static Dictionary<string, object> FromStrings(IEnumerable<KeyValuePair<string, string>> values) =>
        values.ToDictionary(pair => pair.Key, pair => (object)pair.Value, StringComparer.OrdinalIgnoreCase);

    internal static Dictionary<string, string> ToStrings<TValue>(IEnumerable<KeyValuePair<string, TValue>> values)
    {
        var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in values)
            if (ToText(value) is { } text) strings[key] = text;
        return strings;
    }

    private static string? ToText(object? value) => value switch
    {
        string text => text,
        long integer => integer.ToString(CultureInfo.InvariantCulture),
        double number => number.ToString(CultureInfo.InvariantCulture),
        bool boolean => boolean.ToString(CultureInfo.InvariantCulture),
        DateTimeOffset timestamp => timestamp.ToString("O", CultureInfo.InvariantCulture),
        _ => null
    };
}

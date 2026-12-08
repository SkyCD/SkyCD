using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

internal sealed class MetadataProperties
{
    private readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);

    internal MetadataProperties(IReadOnlyDictionary<string, string>? initial)
    {
        if (initial is not null) Merge(initial);
    }

    internal IReadOnlyDictionary<string, string>? Snapshot() => values.Count == 0 ? null
        : new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(values, values.Comparer));

    internal void Merge(IReadOnlyDictionary<string, string> facts)
    {
        foreach (var (key, value) in facts) Add(key, value);
    }

    internal void Merge(IReadOnlyList<MediaMetadataValue>? fields)
    {
        if (fields is null) return;
        foreach (var field in fields)
        {
            var value = field.Type switch
            {
                MediaMetadataType.Text => field.Text,
                MediaMetadataType.Integer => field.Integer?.ToString(CultureInfo.InvariantCulture),
                MediaMetadataType.Number => field.Number?.ToString(CultureInfo.InvariantCulture),
                MediaMetadataType.Boolean => field.Boolean?.ToString(CultureInfo.InvariantCulture),
                MediaMetadataType.Timestamp => field.Timestamp?.ToString("O", CultureInfo.InvariantCulture),
                _ => null
            };
            Add(field.Key, value);
        }
    }

    private void Add(string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value)) values.TryAdd(key, value);
    }
}

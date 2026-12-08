using System;
using System.Collections.Generic;
using System.Globalization;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

internal sealed class MetadataProperties
{
    private readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);

    internal MetadataProperties(IEnumerable<KeyValuePair<string, string>>? initial)
    {
        if (initial is not null) Merge(initial);
    }

    internal Dictionary<string, string> Snapshot() => new(values, values.Comparer);

    internal void AcceptEdits(Dictionary<string, string> edited, Dictionary<string, string>? results = null)
    {
        if (results is not null)
        {
            foreach (var key in values.Keys)
                if (!edited.ContainsKey(key)) results.Remove(key);
            foreach (var (key, value) in edited)
                if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value) &&
                    (!values.TryGetValue(key, out var previous) || previous != value))
                    results[key] = value;
        }

        values.Clear();
        Merge(edited);
    }

    internal void Merge(IEnumerable<KeyValuePair<string, string>> facts)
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

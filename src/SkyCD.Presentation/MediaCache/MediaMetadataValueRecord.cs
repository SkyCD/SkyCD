using System;
using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Properties;

namespace SkyCD.Presentation.MediaCache;

/// <summary>
/// Stored form of a gathered property, with its scalar payload and type for offline display.
/// </summary>
public sealed class MediaMetadataValueRecord
{
    public string Key { get; set; } = string.Empty;

    public CachedMetadataType Type { get; set; }

    public string? Text { get; set; }

    public long? Integer { get; set; }

    public double? Number { get; set; }

    public bool? Boolean { get; set; }

    public DateTimeOffset? Timestamp { get; set; }

    public static List<MediaMetadataValueRecord> FromProperties(IReadOnlyDictionary<string, object>? properties)
    {
        var values = new List<MediaMetadataValueRecord>();
        foreach (var (key, value) in properties ?? (IEnumerable<KeyValuePair<string, object>>)[])
        {
            if (key == KnownPropertyKeys.Thumbnail) continue;

            var record = value switch
            {
                string text => new MediaMetadataValueRecord { Type = CachedMetadataType.Text, Text = text },
                long integer => new MediaMetadataValueRecord { Type = CachedMetadataType.Integer, Integer = integer },
                double number => new MediaMetadataValueRecord { Type = CachedMetadataType.Number, Number = number },
                bool boolean => new MediaMetadataValueRecord { Type = CachedMetadataType.Boolean, Boolean = boolean },
                DateTimeOffset timestamp => new MediaMetadataValueRecord { Type = CachedMetadataType.Timestamp, Timestamp = timestamp },
                _ => null
            };
            if (record is null) continue;
            record.Key = key;
            values.Add(record);
        }
        return values;
    }

    /// <summary>The single payload that matches <see cref="Type"/>, or null when unset.</summary>
    public object? GetPayload() => Type switch
    {
        CachedMetadataType.Text => Text,
        CachedMetadataType.Integer => Integer,
        CachedMetadataType.Number => Number,
        CachedMetadataType.Boolean => Boolean,
        CachedMetadataType.Timestamp => Timestamp,
        _ => null
    };
}

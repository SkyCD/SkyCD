using System;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Presentation.MediaCache;

/// <summary>
/// Persisted form of <see cref="MediaMetadataField"/>. The schema travels with the record so captured
/// metadata stays describable offline, after the producing plugin is disabled or uninstalled.
/// </summary>
public sealed class MediaMetadataFieldRecord
{
    public string Key { get; set; } = string.Empty;

    public CachedMetadataType? Type { get; set; }

    public string? Unit { get; set; }

    /// <summary>
    /// Legacy role stored in cache records written before catalog behavior was identified by property name.
    /// </summary>
    public CachedMetadataFieldRole Role { get; set; }

    public static MediaMetadataFieldRecord From(MediaMetadataField field)
    {
        ArgumentNullException.ThrowIfNull(field);

        return new MediaMetadataFieldRecord
        {
            Key = field.Key,
            Unit = field.Unit
        };
    }

    public MediaMetadataField ToField() => new(Key, Unit);
}

using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Presentation.MediaCache;

/// <summary>
/// Persisted property declaration from a <see cref="MediaMetadataSchema"/>. The schema travels with the record so captured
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

    public static List<MediaMetadataFieldRecord> FromSchema(MediaMetadataSchema? schema) =>
        schema is null
            ? []
            : schema.PropertyKeys.Select(key => new MediaMetadataFieldRecord
            {
                Key = key,
                Unit = schema.Units?.GetValueOrDefault(key)
            }).ToList();
}

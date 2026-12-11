using System.Collections.Generic;
using System.Linq;

namespace SkyCD.Presentation.MediaCache;

/// <summary>Stored field information from a metadata capture.</summary>
public sealed class MediaMetadataFieldRecord
{
    public string Key { get; set; } = string.Empty;

    public CachedMetadataType? Type { get; set; }

    public string? Unit { get; set; }

    /// <summary>
    /// Legacy role stored in cache records written before catalog behavior was identified by property name.
    /// </summary>
    public CachedMetadataFieldRole Role { get; set; }

    public static List<MediaMetadataFieldRecord> FromKeys(IEnumerable<string>? keys) =>
        keys?.Select(key => new MediaMetadataFieldRecord { Key = key }).ToList() ?? [];
}

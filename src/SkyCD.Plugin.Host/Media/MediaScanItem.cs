using System;
using System.Collections.Generic;

namespace SkyCD.Plugin.Host.Media;

/// <summary>Source information the host uses to select and invoke gatherers.</summary>
public sealed record MediaScanItem(string Extension, string? ContentType, long Length, string? GroupKey = null)
{
    public string? FileName { get; init; }

    public IDictionary<string, object> Properties { get; init; } =
        new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
}

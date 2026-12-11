using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Properties;

namespace SkyCD.Plugin.Host.Media;

/// <summary>Source information the host uses to select and invoke gatherers.</summary>
public sealed record MediaScanItem(string Extension, string? ContentType, long Length, string? GroupKey = null)
{
    public string? FileName { get; init; }

    public IDictionary<string, object?> Properties { get; init; } = new PropertiesCollection();
}

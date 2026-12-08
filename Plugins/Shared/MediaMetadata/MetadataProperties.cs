using System.Collections.Generic;

namespace SkyCD.Plugin.Shared.MediaMetadata;

internal static class MetadataProperties
{
    private const int MaxValueLength = 4000;

    public static void SetIfMissing(this Dictionary<string, string> properties, string key, string? value)
    {
        if (!properties.ContainsKey(key))
        {
            properties.SetValue(key, value);
        }
    }

    public static void SetValue(this Dictionary<string, string> properties, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value)) return;

        var trimmed = value.Trim();
        properties[key] = trimmed.Length > MaxValueLength ? trimmed[..MaxValueLength] : trimmed;
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SkyCD.Documents;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Presentation.MediaCache;

internal static class CatalogImdbLookup
{
    internal static OnlineMetadataRequest? CreateRequest(CatalogDocument entry, string title, string language,
        bool isVideo, int? confirmedId = null, Func<int?>? findNeighborSeries = null, string? collectedId = null)
    {
        var id = confirmedId?.ToString(CultureInfo.InvariantCulture);
        if (id is null && isVideo)
        {
            id = ReadId(entry, "ImdbId") ?? ReadId(entry, "ScannedImdbId")
                ?? ValidateId(collectedId) ?? findNeighborSeries?.Invoke()?.ToString(CultureInfo.InvariantCulture);
        }

        return id is null ? null : new OnlineMetadataRequest(title, null, language)
        {
            Properties = new Dictionary<string, string> { ["ImdbId"] = id }
        };
    }

    private static string? ReadId(CatalogDocument entry, string key)
    {
        return entry.Properties.TryGetValue(key, out var value) ? ValidateId(value?.ToString()) : null;
    }

    private static string? ValidateId(string? value)
    {
        if (value?.Trim() is not { } id) return null;
        var digits = id.StartsWith("tt", StringComparison.OrdinalIgnoreCase) ? id[2..] : id;
        return digits.TrimStart('0').Length > 0 && digits.All(char.IsAsciiDigit) ? id : null;
    }
}

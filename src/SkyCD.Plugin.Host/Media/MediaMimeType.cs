using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyCD.Plugin.Host.Media;

/// <summary>Normalizes MIME types and validates types before storing them in the catalog.</summary>
public static class MediaMimeType
{
    // Values that carry no information about the content. They describe "some bytes" rather than a format,
    // so a signature match against them is always an improvement and they are never published as a result.
    private static readonly HashSet<string> GenericTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "*/*",
        "application/octet-stream",
        "binary/octet-stream",
        "application/x-octet-stream",
        "application/unknown",
        "application/x-unknown",
        "application/binary",
        "application/x-binary",
        "application/x-empty",
        "application/x-download",
        "application/force-download",
        // Archive signatures identify a container, not the format inside it, so they never refine a type.
        "application/x-compressed",
        "application/x-zip-compressed"
    };

    /// <summary>True when the type is absent, malformed or one of the content-neutral placeholders.</summary>
    public static bool IsGeneric(string? mimeType)
    {
        var normalized = Normalize(mimeType);
        return normalized is null || normalized.IndexOf('/') < 1 || GenericTypes.Contains(normalized);
    }

    /// <summary>Lowercase type and subtype without parameters, or null when nothing usable is left.</summary>
    public static string? Normalize(string? mimeType)
    {
        if (string.IsNullOrWhiteSpace(mimeType))
        {
            return null;
        }

        var value = mimeType.Trim();
        var separator = value.IndexOf(';');
        if (separator >= 0)
        {
            value = value[..separator].Trim();
        }

        return value.Length == 0 ? null : value.ToLowerInvariant();
    }

    /// <summary>
    /// Returns the one detected type that should replace <paramref name="current"/>, or null when the current
    /// type is already specific or the detectors do not agree on a single usable result.
    /// </summary>
    public static string? SelectRefined(string? current, IEnumerable<string?> detected)
    {
        ArgumentNullException.ThrowIfNull(detected);

        if (!IsGeneric(current))
        {
            return null;
        }

        var candidates = detected
            .Select(Normalize)
            .Where(candidate => candidate is not null && !IsGeneric(candidate))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return candidates.Length == 1 ? candidates[0] : null;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

/// <summary>
/// Host-owned MIME type facts shared with plugins: the catalog property that stores a resolved type and the
/// schema field a metadata provider publishes to refine a generic one. A provider that declares a text field
/// named <see cref="SchemaFieldKey"/> is treated as a content-type detector, so the host runs it before the
/// other collectors and hands them the refined type.
/// </summary>
public static class MediaMimeType
{
    /// <summary>Catalog property that keeps the resolved type after the source is gone.</summary>
    public const string PropertyKey = "mimetype";

    /// <summary>Metadata schema field a provider publishes the detected type under.</summary>
    public const string SchemaFieldKey = "MimeType";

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

    /// <summary>True when the schema declares the text field the host reads a refined type from.</summary>
    public static bool DeclaresDetectionField(MediaMetadataSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        return schema.Fields.Any(field =>
            field.Type == MediaMetadataType.Text &&
            string.Equals(field.Key, SchemaFieldKey, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The detection value published by a captured result, or null.</summary>
    public static string? ReadDetected(MediaMetadataSchema? schema, MediaExtractionResult? extraction)
    {
        if (schema is null || extraction is null || !DeclaresDetectionField(schema))
        {
            return null;
        }

        return extraction.Values
            .Where(value => value.Type == MediaMetadataType.Text &&
                            string.Equals(value.Key, SchemaFieldKey, StringComparison.OrdinalIgnoreCase))
            .Select(value => value.Text)
            .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
    }
}

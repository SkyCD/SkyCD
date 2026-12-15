using System;
using System.Collections.Generic;
using System.Linq;
using Couchbase.Lite;
using SkyCD.Documents.Collections;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;

namespace SkyCD.Presentation.MediaCache;

internal static class CatalogMetadataProperties
{
    internal static PropertiesCollection Create(IReadOnlyDictionary<string, object>? values)
    {
        var properties = new PropertiesCollection();
        if (values is not null)
        {
            foreach (var (key, value) in values)
            {
                properties[key] = value;
            }
        }

        Normalize(properties);
        return properties;
    }

    internal static void Normalize(PropertiesCollection properties)
    {
        foreach (var (key, value) in properties.ToArray())
        {
            if (IsImage(key))
            {
                if (value is not byte[] image || MediaPreviewFormat.Detect(image) is null)
                {
                    properties.Remove(key);
                }
            }
            else if (string.IsNullOrWhiteSpace(key) ||
                (MediaAnnotationPolicy.IsScanFact(key) && !key.Equals(KnownPropertyKeys.MimeType, StringComparison.OrdinalIgnoreCase)) ||
                value is not (string or bool or long or double or DateTimeOffset))
            {
                properties.Remove(key);
            }
        }
    }

    internal static (string Key, string ContentType, byte[] Bytes)? ReadImage(PropertiesCollection properties, bool preferCover = false)
    {
        foreach (var key in preferCover
            ? new[] { KnownPropertyKeys.CoverImage, KnownPropertyKeys.Thumbnail }
            : new[] { KnownPropertyKeys.Thumbnail, KnownPropertyKeys.CoverImage })
        {
            if (ReadImage(properties, key) is { } image) return (key, image.ContentType, image.Bytes);
        }

        return null;
    }

    internal static (string ContentType, byte[] Bytes)? ReadImage(PropertiesCollection properties, string key) =>
        properties.GetValueOrDefault(key) switch
        {
            Blob { Content: { Length: > 0 } content, ContentType: { } mediaType } => (mediaType, content),
            byte[] bytes when MediaPreviewFormat.Detect(bytes) is { } contentType => (contentType, bytes),
            _ => null
        };

    internal static bool IsUserControlledProperty(string key) =>
        key.Equals(KnownPropertyKeys.Comment, StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Comments", StringComparison.OrdinalIgnoreCase) ||
        key.Equals(KnownPropertyKeys.Description, StringComparison.OrdinalIgnoreCase) ||
        key.Equals(KnownPropertyKeys.Rating, StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Tags", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Status", StringComparison.OrdinalIgnoreCase) ||
        key.Equals(KnownPropertyKeys.ItemLocation, StringComparison.OrdinalIgnoreCase);

    internal static bool IsSearchableProperty(string key, object? value) =>
        !string.IsNullOrWhiteSpace(key) && !MediaAnnotationPolicy.IsScanFact(key) &&
        value is string or bool or long or double or DateTimeOffset;

    private static bool IsImage(string key) =>
        key.Equals(KnownPropertyKeys.Thumbnail, StringComparison.OrdinalIgnoreCase) ||
        key.Equals(KnownPropertyKeys.CoverImage, StringComparison.OrdinalIgnoreCase);
}

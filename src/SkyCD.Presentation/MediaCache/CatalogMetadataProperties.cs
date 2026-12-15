using SkyCD.Core.Catalog;
using System;
using System.Collections.Generic;
using System.Linq;
using Couchbase.Lite;
using SkyCD.Documents.Collections;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Scanning;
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

    internal static void Normalize(IDictionary<string, object?> properties)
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
            else if (!IsSearchableProperty(key, value))
            {
                properties.Remove(key);
            }
        }
    }

    internal static (string Key, string ContentType, byte[] Bytes)? ReadImage(IDictionary<string, object?> properties, bool preferCover = false)
    {
        foreach (var key in preferCover
            ? new[] { KnownPropertyKeys.CoverImage, KnownPropertyKeys.Thumbnail }
            : new[] { KnownPropertyKeys.Thumbnail, KnownPropertyKeys.CoverImage })
        {
            if (ReadImage(properties, key) is { } image) return (key, image.ContentType, image.Bytes);
        }

        return null;
    }

    internal static (string ContentType, byte[] Bytes)? ReadImage(IDictionary<string, object?> properties, string key) =>
        (properties.TryGetValue(key, out var value) ? value : null) switch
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
        !string.IsNullOrWhiteSpace(key) &&
        !SourceFields.Contains(key) &&
        !InternetSourceRefreshSettings.IsCredentialStorageProperty(key) &&
        !CatalogPropertyProtection.IsEncrypted(value) &&
        value is string or bool or long or double or DateTimeOffset;

    private static readonly HashSet<string> SourceFields = new(StringComparer.OrdinalIgnoreCase)
    {
        KnownPropertyKeys.FullName,
        KnownPropertyKeys.RealDirectoryFullName,
        KnownPropertyKeys.RealDirectoryName,
        KnownPropertyKeys.RootDirectory,
        KnownPropertyKeys.ItemLocation,
        "LocationId",
        CatalogRecordProjection.SourceTypeProperty
    };

    private static bool IsImage(string key) =>
        key.Equals(KnownPropertyKeys.Thumbnail, StringComparison.OrdinalIgnoreCase) ||
        key.Equals(KnownPropertyKeys.CoverImage, StringComparison.OrdinalIgnoreCase);
}

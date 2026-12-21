using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Scanning.Metadata.Gathering;

namespace SkyCD.Presentation.Scanning;

/// <summary>
/// Derives the media target of any catalog root and applies captured values to it, so every scan flow hands
/// capabilities the same description of the medium instead of a drive-only one. A root can be a mounted
/// volume, an optical disc, a folder, a single file, a network location or a folder filled by a plugin source.
/// </summary>
public static class MediaRootInputFactory
{
    private const string UrlKey = "URL";

    /// <summary>Describes the medium of an existing catalog root.</summary>
    public static MetadataGatheringInput FromCatalogRoot(CatalogDocument root, string? fallbackPath = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        var path = LocationOf(root) ?? fallbackPath;
        return new MetadataGatheringInput
        {
            Path = path,
            FileName = root.Type == CatalogDocumentType.File ? Path.GetFileName(path) : null
        };
    }

    /// <summary>Describes the address of an enumerated drive.</summary>
    public static MetadataGatheringInput FromDrive(MediaDriveInfo drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return new MetadataGatheringInput { Path = drive.RootDirectory };
    }

    public static PropertiesCollection GatheringProperties(PropertiesCollection properties, string? name)
    {
        var result = new PropertiesCollection(properties);
        if (name is not null)
            result[KnownPropertyKeys.Name] = name;
        return result;
    }

    /// <summary>
    /// Captures the target and writes the first value of each key into the root properties. Capture is
    /// best-effort enrichment: plugin failures are reported at the provider boundary and never break a scan.
    /// </summary>
    public static void Capture(PropertiesCollection properties, IMediaRootMetadataProvider? provider,
        MetadataGatheringInput target, string? name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(properties);
        ArgumentNullException.ThrowIfNull(target);
        if (provider is null)
        {
            return;
        }

        try
        {
            // Traversal is synchronous, so scans already run on a worker thread; waiting here keeps captured
            // values on the scan result instead of publishing a second time.
            var captures = provider.CapturePropertiesAsync(target, GatheringProperties(properties, name), cancellationToken)
                .ConfigureAwait(false).GetAwaiter().GetResult();
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var capture in captures)
            {
                foreach (var (key, value) in capture.Properties)
                {
                    var text = FormatValue(value);
                    if (text is not null && seenKeys.Add(key))
                    {
                        properties[key] = text;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Media metadata is optional; a broken plugin must not fail the surrounding scan.
        }
    }

    private static string? LocationOf(CatalogDocument root) =>
        Text(root.Properties, KnownPropertyKeys.RootDirectory)
        ?? Text(root.Properties, KnownPropertyKeys.FullName)
        ?? Text(root.Properties, UrlKey);

    private static string? Text(PropertiesCollection properties, string key) =>
        properties.TryGetValue(key, out var value) && value is not null ? value.ToString() : null;

    private static string? FormatValue(object value) => value switch
    {
        string text => text,
        long integer => integer.ToString(CultureInfo.InvariantCulture),
        double number => number.ToString(CultureInfo.InvariantCulture),
        bool boolean => boolean.ToString(),
        DateTimeOffset timestamp => timestamp.ToString("O", CultureInfo.InvariantCulture),
        _ => null
    };
}

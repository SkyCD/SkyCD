using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;

namespace SkyCD.Presentation.MediaCache;

/// <summary>Identifies scanner-owned facts and catalog annotations.</summary>
public static class MediaAnnotationPolicy
{
    /// <summary>Property keys written by catalog scanning, media capture and scan publication.</summary>
    private static readonly HashSet<string> ScanFactKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        KnownPropertyKeys.Name,
        KnownPropertyKeys.Size,
        KnownPropertyKeys.LastWriteTime,
        KnownPropertyKeys.LastAccessTime,
        KnownPropertyKeys.CreationTime,
        "IsReadOnly",
        KnownPropertyKeys.Attributes,
        KnownPropertyKeys.FullName,
        KnownPropertyKeys.RealDirectoryFullName,
        KnownPropertyKeys.RealDirectoryName,
        KnownPropertyKeys.VolumeLabel,
        "VolumeSerialNumber",
        KnownPropertyKeys.RootDirectory,
        KnownPropertyKeys.AvailableFreeSpace,
        KnownPropertyKeys.TotalFreeSpace,
        KnownPropertyKeys.TotalSize,
        KnownPropertyKeys.DriveType,
        KnownPropertyKeys.DriveFormat,
        KnownPropertyKeys.MimeType,
        KnownPropertyKeys.Icon,
        "ContentsState",
        "ScanErrorSummary"
    };

    /// <summary>Property keys that are always treated as user annotations.</summary>
    private static readonly HashSet<string> KnownUserKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Comments",
        "Tags",
        "Rating",
        "Status",
        "LocationId",
        KnownPropertyKeys.ItemLocation
    };

    public static bool IsScanFact(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        return ScanFactKeys.Contains(key);
    }

    /// <summary>
    /// A property is a user annotation when it is a known user key or was not written by scanning, for the properties editor.
    /// </summary>
    public static bool IsUserAnnotation(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        return KnownUserKeys.Contains(key) || !ScanFactKeys.Contains(key);
    }
}

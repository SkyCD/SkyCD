using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Avalonia.Data.Converters;
using Avalonia.Media;
using IconifyBundle;
using SkyCD.App.Icons;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Imaging;
using FsPath = SkyCD.IO.FileSystem.Path;

namespace SkyCD.App.Converters;

/// <summary>
/// Converts a catalog icon glyph key (e.g. "folder", "ext:pdf", base64/file path) to an image.
/// Semantic glyph keys paint fitting colored Twemoji artwork through the shared emoji pipeline; per-file
/// extension keys, captured/embedded custom icons, file paths and plugin custom icons keep resolving through
/// the platform/portable icon pipeline.
/// </summary>
public sealed class CatalogIconConverter : IValueConverter
{
    private const int DefaultIconSize = 16;
    private static readonly ImageCache<(string Key, int PixelSize)> IconCache = new(
        EqualityComparer<(string Key, int PixelSize)>.Create(
            static (left, right) => left.PixelSize == right.PixelSize &&
                StringComparer.OrdinalIgnoreCase.Equals(left.Key, right.Key),
            static key => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(key.Key), key.PixelSize)));

    public static IIconResolver? CustomResolver { get; set; }

    public static void ClearCache()
    {
        IconCache.Clear();
        FileTypeIconResolver.ClearCache();
    }

    public static IImage? Resolve(string? key, int pixelSize = DefaultIconSize)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return GetDefaultFileIcon();
        }

        pixelSize = Math.Clamp(pixelSize, 1, 256);
        key = key.Trim();
        // Resolve extension fallbacks through the shared cache on every lookup.
        return IconCache.GetOrLoad((key, pixelSize), static entry => ResolveAppIcon(entry.Key, entry.PixelSize))
               ?? ResolveFileFallback(key, pixelSize);
    }

    private static IImage? ResolveAppIcon(string key, int pixelSize)
    {
        if (CustomResolver is not null)
        {
            try
            {
                var custom = CustomResolver.ResolveIcon(key);
                if (custom is not null)
                {
                    return custom;
                }
            }
            catch
            {
                // Fall back gracefully
            }
        }

        if (LoadEmoji(key) is { } emoji)
        {
            return emoji;
        }

        if (key.StartsWith("ext:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (BitmapLoader.HasEmbeddedDataPrefix(key))
        {
            return BitmapLoader.TryLoadEmbedded(key) ?? GetDefaultFileIcon();
        }

        if (key.StartsWith("avares://", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return BitmapLoader.LoadResource(new Uri(key));
            }
            catch
            {
                return GetDefaultFileIcon();
            }
        }

        if (File.Exists(key))
        {
            return BitmapLoader.TryLoadFile(key);
        }

        return BitmapLoader.TryLoadEmbedded(key);
    }

    private static IImage? LoadEmoji(string key)
    {
        var icon = key.Equals(CatalogDocument.CaptureFolderIconGlyph, StringComparison.OrdinalIgnoreCase)
            ? CatalogDocument.CaptureFolderArtwork
            : CatalogDocumentTypeExtensions.ResolveIconArtwork(key);

        return icon is { } artwork ? IconArtworkResolver.Create(artwork) : null;
    }

    private static IImage? ResolveFileFallback(string key, int pixelSize)
    {
        if (key.StartsWith("ext:", StringComparison.OrdinalIgnoreCase))
        {
            return ResolveExtensionIcon(key[4..], pixelSize);
        }

        return ResolveExtensionIcon(Path.GetExtension(key), pixelSize);
    }

    public static IImage? ResolveExtensionIcon(string? extension, int pixelSize = DefaultIconSize)
    {
        var ext = FsPath.NormalizeExtension(extension);
        if (string.IsNullOrWhiteSpace(ext))
        {
            return FileTypeIconResolver.ResolveExtension(ext, pixelSize) ?? GetDefaultFileIcon();
        }

        if (CustomResolver is not null)
        {
            try
            {
                var custom = CustomResolver.ResolveIcon("ext:" + ext);
                if (custom is not null)
                {
                    return custom;
                }
            }
            catch
            {
                // Fall back gracefully
            }
        }

        return FileTypeIconResolver.ResolveExtension(ext, pixelSize) ?? GetDefaultFileIcon();
    }

    private static IImage? GetDefaultFileIcon()
    {
        try
        {
            return IconArtworkResolver.Create(Twemoji.OpticalDisk);
        }
        catch
        {
            return null;
        }
    }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return Resolve(value?.ToString(), parameter is int pixelSize ? pixelSize : DefaultIconSize);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

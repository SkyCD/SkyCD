using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkyCD.App.Icons;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Icons;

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
    private static readonly ConcurrentDictionary<int, ConcurrentDictionary<string, IImage?>> IconCaches = new();
    private static readonly object DefaultIconCacheLock = new();
    private static IImage? defaultFileIcon;

    public static IIconResolver? CustomResolver { get; set; }

    public static void ClearCache()
    {
        IconCaches.Clear();
        FileIconResolver.ClearCache();
        lock (DefaultIconCacheLock)
        {
            defaultFileIcon = null;
        }
    }

    public static IImage? Resolve(string? key, int pixelSize = DefaultIconSize)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return GetDefaultFileIcon();
        }

        pixelSize = Math.Clamp(pixelSize, 1, 256);
        var cache = IconCaches.GetOrAdd(pixelSize, static _ => new(StringComparer.OrdinalIgnoreCase));
        key = key.Trim();
        // Resolve extension fallbacks through the shared cache on every lookup.
        return cache.GetOrAdd(key, normalizedKey => ResolveAppIcon(normalizedKey, pixelSize))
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

        if (key.Equals(CatalogDocument.InstallerIconGlyph, StringComparison.OrdinalIgnoreCase))
        {
            return FileIconResolver.ResolveInstaller(pixelSize) ?? GetDefaultFileIcon();
        }

        if (key.Equals(CatalogDocument.PdfDocumentIconGlyph, StringComparison.OrdinalIgnoreCase))
        {
            return FileIconResolver.ResolvePdfDocument() ?? GetDefaultFileIcon();
        }

        if (LoadEmoji(key) is { } emoji)
        {
            return emoji;
        }

        if (key.StartsWith("ext:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (IconBitmapLoader.HasEmbeddedDataPrefix(key))
        {
            return IconBitmapLoader.TryLoadEmbedded(key) ?? GetDefaultFileIcon();
        }

        if (key.StartsWith("avares://", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return LoadBitmap(key);
            }
            catch
            {
                return GetDefaultFileIcon();
            }
        }

        if (File.Exists(key))
        {
            return IconBitmapLoader.TryLoadFile(key, pixelSize);
        }

        return IconBitmapLoader.TryLoadEmbedded(key);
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
        var ext = FileIconResolver.NormalizeExtension(extension);
        if (string.IsNullOrWhiteSpace(ext))
        {
            return GetDefaultFileIcon();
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

        return FileIconResolver.ResolveExtension(ext, pixelSize) ?? GetDefaultFileIcon();
    }

    private static IImage? GetDefaultFileIcon()
    {
        lock (DefaultIconCacheLock)
        {
            try
            {
                // The default file icon paints the real-emoji variant of the legacy asset (issue #3129);
                // the bitmap stays only as a last resort when the Twemoji lookup has no such artwork.
                return defaultFileIcon ??= AssetEmojiMapping.Load(AssetEmojiMapping.DefaultFileIconAsset)
                    ?? LoadBitmap("avares://SkyCD.App/Assets/add-from-media.png");
            }
            catch
            {
                return null;
            }
        }
    }

    private static Bitmap LoadBitmap(string uri)
    {
        var uriObj = new Uri(uri);
        using var stream = AssetLoader.Open(uriObj);
        return new Bitmap(stream);
    }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return Resolve(value?.ToString(), parameter is int pixelSize ? pixelSize : DefaultIconSize);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

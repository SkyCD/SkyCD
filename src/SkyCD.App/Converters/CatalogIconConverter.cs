using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using IconifyBundle;
using SkyCD.App.Icons;
using SkyCD.Documents;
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
    // IconifyBundle materialises an asset for a strongly-typed member access it can see at compile time, so
    // every entry names a Twemoji member; a name looked up at runtime would ship no artwork at all. The
    // recorded name is the asset that member writes out, which lets a test read the shipped SVG.
    private static readonly Dictionary<string, (string Name, Func<Icon> Icon)> EmojiMap = new(StringComparer.OrdinalIgnoreCase)
    {
        // Tree node icons
        ["library"] = ("books", () => Twemoji.Books),
        ["movies"] = ("clapper-board", () => Twemoji.ClapperBoard),
        ["music"] = ("musical-notes", () => Twemoji.MusicalNotes),
        ["projects"] = ("card-index-dividers", () => Twemoji.CardIndexDividers),

        // Browser item icons
        ["file"] = ("page-facing-up", () => Twemoji.PageFacingUp),
        ["folder"] = ("file-folder", () => Twemoji.FileFolder),
        [CatalogDocument.CaptureFolderIconGlyph] = ("camera", () => Twemoji.Camera),
        ["network-folder"] = ("card-file-box", () => Twemoji.CardFileBox),
        ["video"] = ("film-projector", () => Twemoji.FilmProjector),
        ["audio"] = ("speaker-high-volume", () => Twemoji.SpeakerHighVolume),
        ["cd"] = ("optical-disk", () => Twemoji.OpticalDisk),
        ["network"] = ("globe-with-meridians", () => Twemoji.GlobeWithMeridians),

        // Toolbar icons
        ["toolbar-new"] = ("page-facing-up", () => Twemoji.PageFacingUp),
        ["toolbar-open"] = ("open-file-folder", () => Twemoji.OpenFileFolder),
        ["toolbar-save"] = ("floppy-disk", () => Twemoji.FloppyDisk),

        // Status icons
        ["check"] = ("check-mark-button", () => Twemoji.CheckMarkButton),
        ["check-check"] = ("check-box-with-check", () => Twemoji.CheckBoxWithCheck),
        ["clock"] = ("alarm-clock", () => Twemoji.AlarmClock),
        ["star"] = ("star", () => Twemoji.Star),
        ["list-todo"] = ("spiral-notepad", () => Twemoji.SpiralNotepad),
        ["pause"] = ("pause-button", () => Twemoji.PauseButton),
        ["x-circle"] = ("cross-mark", () => Twemoji.CrossMark),
        ["calendar-plus"] = ("calendar", () => Twemoji.Calendar),
        ["rotate-ccw"] = ("counterclockwise-arrows-button", () => Twemoji.CounterclockwiseArrowsButton),
        ["package-check"] = ("package", () => Twemoji.Package),
        ["handshake"] = ("handshake", () => Twemoji.Handshake),
        ["search"] = ("magnifying-glass-tilted-left", () => Twemoji.MagnifyingGlassTiltedLeft),
        ["warning"] = ("warning", () => Twemoji.Warning),
        ["archive"] = ("file-cabinet", () => Twemoji.FileCabinet),
        ["circle"] = ("white-circle", () => Twemoji.WhiteCircle),
    };

    private static readonly ConcurrentDictionary<string, DrawingImage> EmojiImages = new(StringComparer.OrdinalIgnoreCase);

    private const int DefaultIconSize = 16;
    private static readonly ConcurrentDictionary<int, ConcurrentDictionary<string, IImage?>> IconCaches = new();
    private static readonly object DefaultIconCacheLock = new();
    private static Bitmap? defaultFileIcon;

    public static IIconResolver? CustomResolver { get; set; }

    /// <summary>Every semantic glyph key that paints colored Twemoji artwork. Seam for tests.</summary>
    internal static IEnumerable<string> EmojiKeys => EmojiMap.Keys;

    /// <summary>The Twemoji asset a semantic glyph key paints. Seam for tests.</summary>
    internal static string EmojiNameFor(string key) => EmojiMap[key].Name;

    public static void ClearCache()
    {
        IconCaches.Clear();
        EmojiImages.Clear();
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

    private static DrawingImage? LoadEmoji(string key)
    {
        if (!EmojiMap.TryGetValue(key, out var entry))
        {
            return null;
        }

        return EmojiImages.GetOrAdd(key, _ => IconifyArtwork.Create(entry.Icon()));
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

    private static Bitmap? GetDefaultFileIcon()
    {
        lock (DefaultIconCacheLock)
        {
            try
            {
                return defaultFileIcon ??= LoadBitmap("avares://SkyCD.App/Assets/add-from-media.png");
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

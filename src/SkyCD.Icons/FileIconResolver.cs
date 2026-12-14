using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkyCD.Files.IconResolver;
using SkyCD.Imaging;
using SkyCD.Media.Imaging;
using Resolver = SkyCD.Files.IconResolver.FileIconResolver;

namespace SkyCD.Icons;

public static class FileIconResolver
{
    private static ConcurrentDictionary<(string Extension, int Size), Lazy<IImage?>> bitmaps = new();

    public static IImage? ResolveExtension(string? extension, int pixelSize = 16) =>
        Volatile.Read(ref bitmaps).GetOrAdd((NormalizeExtension(extension), pixelSize), static key =>
            new Lazy<IImage?>(() => LoadExtension(key.Extension, key.Size))).Value;

    public static void ClearCache()
    {
        Resolver.ClearCache();
        Interlocked.Exchange(ref bitmaps, new());
    }

    public static string NormalizeExtension(string? extension) =>
        (extension ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant();

    public static Bitmap? ResolveWindowsPath(string path, int pixelSize = 16) =>
        Resolver.ResolveWindowsPath(path, pixelSize) is { } icon ? DecodeBitmap(icon.Data) : null;

    public static Bitmap? ResolveInstaller(int pixelSize = 16) => LoadFallback("installer", pixelSize);

    public static Bitmap? ResolvePdfDocument() => LoadFallback("pdf", 16);

    private static IImage? LoadExtension(string extension, int pixelSize)
    {
        try
        {
            if (Resolver.ResolveExtension(extension, pixelSize) is { } icon)
            {
                if (icon.Format == IconFileFormat.Svg)
                {
                    using var stream = new MemoryStream(icon.Data.ToArray(), writable: false);
                    return ArtworkRenderer.LoadSvg(stream);
                }

                if (icon.Format == IconFileFormat.Tiff)
                {
                    var png = SkyCD.Media.Imaging.Convert.TryConvert(
                        icon.Data, ImageFormat.Tiff, ImageFormat.Png, maximumPixels: 16 * 1024 * 1024);
                    if (png is null)
                    {
                        return LoadFallback(extension, pixelSize);
                    }

                    using var stream = new MemoryStream(png, writable: false);
                    return Bitmap.DecodeToWidth(stream, pixelSize);
                }

                return DecodeBitmap(icon.Data);
            }
        }
        catch
        {
            // A desktop icon may be missing, malformed, or in a format Avalonia cannot render.
        }

        return LoadFallback(extension, pixelSize);
    }

    private static Bitmap? LoadFallback(string extension, int pixelSize) =>
        PortableExtensionIconProvider.Instance.ResolveExtensionIcon(extension, pixelSize) is { } data
            ? DecodeBitmap(data)
            : null;

    private static Bitmap DecodeBitmap(ReadOnlyMemory<byte> data)
    {
        using var stream = new MemoryStream(data.ToArray(), writable: false);
        return new Bitmap(stream);
    }
}

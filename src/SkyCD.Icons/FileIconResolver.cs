using System;
using System.Collections.Concurrent;
using System.Threading;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkyCD.IO.IconResolver;
using SkyCD.Imaging;
using SkyCD.Media.Imaging.Conversion;
using Resolver = SkyCD.IO.IconResolver.FileIconResolver;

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
        Resolver.NormalizeExtension(extension);

    public static Bitmap? ResolveWindowsPath(string path, int pixelSize = 16) =>
        Resolver.ResolveWindowsPath(path, pixelSize) is { } icon ? BitmapLoader.TryLoadBytes(icon.Data) : null;

    public static Bitmap? ResolveInstaller(int pixelSize = 16) => LoadFallback("installer", pixelSize);

    public static Bitmap? ResolvePdfDocument() => LoadFallback("pdf", 16);

    private static IImage? LoadExtension(string extension, int pixelSize)
    {
        try
        {
            if (Resolver.ResolveExtension(extension, pixelSize) is { } icon)
            {
                var image = icon.Format switch
                {
                    IconFileFormat.Svg => ArtworkRenderer.LoadSvg(icon.Data),
                    IconFileFormat.Tiff => ArtworkRenderer.DecodeArtwork(icon.Data, pixelSize, static data =>
                        SkyCD.Media.Imaging.Conversion.Convert.TryConvert(data, ImageFormat.Tiff, ImageFormat.Png)),
                    _ => BitmapLoader.TryLoadBytes(icon.Data)
                };
                if (image is not null)
                {
                    return image;
                }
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
            ? BitmapLoader.TryLoadBytes(data)
            : null;
}

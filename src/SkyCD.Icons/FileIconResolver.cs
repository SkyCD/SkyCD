using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using IconifyBundle;
using SkyCD.IO.IconResolver;
using SkyCD.Imaging;
using SkyCD.Media.Imaging.Conversion;
using SkyCD.Media.Imaging.Rendering;
using FsPath = SkyCD.IO.FileSystem.Path;
using Resolver = SkyCD.IO.IconResolver.FileIconResolver;

namespace SkyCD.Icons;

public static class FileIconResolver
{
    private static ConcurrentDictionary<(string Extension, int Size), Lazy<IImage?>> bitmaps = new();

    public static IImage? ResolveExtension(string? extension, int pixelSize = 16) =>
        Volatile.Read(ref bitmaps).GetOrAdd((FsPath.NormalizeExtension(extension), pixelSize), static key =>
            new Lazy<IImage?>(() => LoadExtension(key.Extension, key.Size))).Value;

    public static void ClearCache()
    {
        Resolver.ClearCache();
        Interlocked.Exchange(ref bitmaps, new());
    }

    public static Bitmap? ResolveWindowsPath(string path, int pixelSize = 16) =>
        Resolver.ResolveWindowsPath(path, pixelSize) is { } icon ? BitmapLoader.TryLoadBytes(icon.Data) : null;

    public static Bitmap? ResolveInstaller(int pixelSize = 16) =>
        RenderArtwork(MaterialIconTheme.Installation, pixelSize);

    public static Bitmap? ResolvePdfDocument() => RenderArtwork(MaterialIconTheme.Pdf, 16);

    private static IImage? LoadExtension(string extension, int pixelSize)
    {
        try
        {
            var icon = Resolver.ResolveExtension(extension, pixelSize);
            if (ReferenceEquals(icon, Resolver.GenericFileIcon))
            {
                return LoadGenericFileIcon(pixelSize);
            }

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
        catch
        {
            // A desktop icon may be missing, malformed, or in a format Avalonia cannot render.
        }

        return LoadGenericFileIcon(pixelSize);
    }

    private static Bitmap? LoadGenericFileIcon(int pixelSize)
    {
        using var stream = new MemoryStream(Resolver.GenericFileIcon.Data.ToArray(), writable: false);
        return RenderSvg(stream, pixelSize);
    }

    private static Bitmap? RenderArtwork(Icon artwork, int pixelSize)
    {
        using var stream = artwork.OpenStream();
        return RenderSvg(stream, pixelSize);
    }

    private static Bitmap? RenderSvg(Stream stream, int pixelSize) =>
        SvgRasterizer.Render(stream, pixelSize, pixelSize, ImageFormat.Png) is { } png
            ? BitmapLoader.TryLoadBytes(png)
            : null;
}

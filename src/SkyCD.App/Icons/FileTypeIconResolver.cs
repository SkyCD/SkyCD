using System;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkyCD.IO.IconResolver;
using SkyCD.Imaging;
using FsPath = SkyCD.IO.FileSystem.Path;
using Resolver = SkyCD.IO.IconResolver.FileIconResolver;

namespace SkyCD.App.Icons;

internal static class FileTypeIconResolver
{
    private static readonly ImageCache<(string Extension, int Size)> Images = new();

    public static IImage? ResolveExtension(string? extension, int pixelSize = 16) =>
        Images.GetOrLoad((FsPath.NormalizeExtension(extension), pixelSize), static key =>
            LoadExtension(key.Extension, key.Size));

    public static void ClearCache()
    {
        Resolver.ClearCache();
        Images.Clear();
    }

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
                IconFileFormat.Tiff => ArtworkRenderer.DecodeArtwork(icon.Data, pixelSize),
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

    private static Bitmap? LoadGenericFileIcon(int pixelSize) =>
        ArtworkRenderer.RasterizeSvg(Resolver.GenericFileIcon.Data, pixelSize, pixelSize);
}

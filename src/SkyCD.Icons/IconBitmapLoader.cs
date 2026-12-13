using System;
using System.IO;
using Avalonia.Media.Imaging;
using SkyCD.Imaging;

namespace SkyCD.Icons;

/// <summary>Loads icon bitmaps from embedded image data and local files.</summary>
public static class IconBitmapLoader
{
    public static bool HasEmbeddedDataPrefix(string data) =>
        data.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) ||
        data.StartsWith("base64:", StringComparison.OrdinalIgnoreCase);

    public static Bitmap? TryLoadEmbedded(string? data) => BitmapLoader.TryLoadEmbedded(data);

    public static Bitmap? TryLoadFile(string? path, int pixelSize = 16)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            if (OperatingSystem.IsWindows() &&
                (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                 path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) &&
                FileIconResolver.ResolveWindowsPath(path, pixelSize) is { } shellIcon)
            {
                return shellIcon;
            }

            return new Bitmap(path);
        }
        catch
        {
            return null;
        }
    }
}

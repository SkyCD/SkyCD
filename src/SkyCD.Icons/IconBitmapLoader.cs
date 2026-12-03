using System;
using System.IO;
using Avalonia.Media.Imaging;

namespace SkyCD.Icons;

/// <summary>Loads icon bitmaps from embedded image data and local files.</summary>
public static class IconBitmapLoader
{
    public static bool HasEmbeddedDataPrefix(string data) =>
        data.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) ||
        data.StartsWith("base64:", StringComparison.OrdinalIgnoreCase);

    public static Bitmap? TryLoadEmbedded(string? data)
    {
        if (string.IsNullOrWhiteSpace(data))
        {
            return null;
        }

        data = data.Trim();
        if (!HasEmbeddedDataPrefix(data) && !LooksLikeBase64(data))
        {
            return null;
        }

        try
        {
            var raw = data;
            var commaIndex = raw.IndexOf(',');
            if (commaIndex >= 0 && raw.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                raw = raw[(commaIndex + 1)..];
            }
            else if (raw.StartsWith("base64:", StringComparison.OrdinalIgnoreCase))
            {
                raw = raw[7..];
            }

            var bytes = Convert.FromBase64String(raw.Trim());
            using var stream = new MemoryStream(bytes);
            return new Bitmap(stream);
        }
        catch
        {
            return null;
        }
    }

    private static bool LooksLikeBase64(string s)
    {
        if (s.Length < 32 || s.Length % 4 != 0)
        {
            return false;
        }

        foreach (var c in s)
        {
            if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '+' || c == '/' || c == '='))
            {
                return false;
            }
        }

        return true;
    }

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

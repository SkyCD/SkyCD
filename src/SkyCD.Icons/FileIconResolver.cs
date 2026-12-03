using System;
using System.Collections.Concurrent;
using System.Threading;
using Avalonia.Media.Imaging;

namespace SkyCD.Icons;

/// <summary>Resolves desktop file icons and supplies portable icons when a desktop icon is unavailable.</summary>
public static class FileIconResolver
{
    private static ConcurrentDictionary<(string Extension, int PixelSize), Lazy<Bitmap?>> extensionIcons = new();

    /// <summary>Returns a shared file icon. Callers must leave the bitmap alive for other consumers.</summary>
    public static Bitmap? ResolveExtension(string? extension, int pixelSize = 16)
    {
        var normalized = NormalizeExtension(extension);
        return Volatile.Read(ref extensionIcons)
            .GetOrAdd((normalized, pixelSize), static key =>
                new Lazy<Bitmap?>(() => ResolveExtensionUncached(key.Extension, key.PixelSize)))
            .Value;
    }

    /// <summary>Refreshes subsequent extension lookups while existing images stay usable.</summary>
    public static void ClearCache()
    {
        LinuxFreeDesktopIconProvider.Instance.ClearMimeCache();
        Interlocked.Exchange(ref extensionIcons, new());
    }

    public static string NormalizeExtension(string? extension) =>
        (extension ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant();

    private static Bitmap? ResolveExtensionUncached(string extension, int pixelSize)
    {
        IFileExtensionIconProvider? desktopProvider = null;
        if (LinuxFreeDesktopIconProvider.Instance.IsEnabled)
        {
            desktopProvider = LinuxFreeDesktopIconProvider.Instance;
        }
        else if (OperatingSystem.IsWindows())
        {
            desktopProvider = WindowsShellIconProvider.Instance;
        }
        else if (OperatingSystem.IsMacOS())
        {
            desktopProvider = MacDesktopIconProvider.Instance;
        }

        try
        {
            if (desktopProvider?.ResolveExtensionIcon(extension, pixelSize) is { } desktopIcon)
            {
                return desktopIcon;
            }
        }
        catch
        {
            // Fall back gracefully if desktop icon lookup fails.
        }

        return PortableExtensionIconProvider.Instance.ResolveExtensionIcon(extension, pixelSize);
    }

    public static Bitmap? ResolveWindowsPath(string path, int pixelSize = 16) =>
        WindowsShellIconProvider.Instance.ResolvePathIcon(path, pixelSize);

    public static Bitmap? ResolveInstaller(int pixelSize = 16) =>
        PortableExtensionIconProvider.Instance.ResolveExtensionIcon("installer", pixelSize);

    public static Bitmap? ResolvePdfDocument() =>
        PortableExtensionIconProvider.Instance.ResolveExtensionIcon("pdf");
}

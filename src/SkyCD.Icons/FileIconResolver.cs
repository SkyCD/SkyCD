using System;
using Avalonia.Media.Imaging;

namespace SkyCD.Icons;

/// <summary>Resolves desktop file icons and supplies portable icons when a desktop icon is unavailable.</summary>
public static class FileIconResolver
{
    public static Bitmap? ResolveExtension(string extension, int pixelSize = 16)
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

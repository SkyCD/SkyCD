using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;

namespace SkyCD.App.Icons;

internal static class LinuxDesktopAssociation
{
    private static readonly Lazy<bool> GioInitialized = new(() =>
    {
        Gio.Module.Initialize();
        return true;
    });

    private static readonly Lazy<bool> PixbufInitialized = new(() =>
    {
        GdkPixbuf.Module.Initialize();
        return true;
    });

    internal static IReadOnlyList<string> GetIconNames(string extension)
    {
        if (!OperatingSystem.IsLinux())
        {
            return [];
        }

        try
        {
            _ = GioInitialized.Value;
            var contentType = Gio.Functions.ContentTypeGuess("file." + extension, [], out var uncertain);
            if (uncertain)
            {
                return [];
            }

            var application = Gio.AppInfoHelper.GetDefaultForType(contentType, mustSupportUris: false);
            using var applicationLifetime = application as IDisposable;
            var icon = application?.GetIcon();
            using var iconLifetime = icon as IDisposable;
            return icon switch
            {
                Gio.ThemedIcon themed => themed.GetNames().Where(IsThemeIconName).ToArray(),
                Gio.FileIcon file => GetIconPath(file),
                _ => []
            };
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or TypeInitializationException)
        {
            return [];
        }
    }

    private static bool IsThemeIconName(string name) =>
        name.Length > 0 && name.IndexOfAny(['/', '\\']) < 0 && name is not "." and not "..";

    private static IReadOnlyList<string> GetIconPath(Gio.FileIcon icon)
    {
        var file = icon.GetFile();
        using var lifetime = file as IDisposable;
        return file.GetPath() is { Length: > 0 } path ? [path] : [];
    }

    internal static Bitmap? LoadSvg(string path, int pixelSize)
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        _ = PixbufInitialized.Value;
        using var pixbuf = GdkPixbuf.Pixbuf.NewFromFileAtScale(path, pixelSize, pixelSize, preserveAspectRatio: true);
        using var output = Gio.MemoryOutputStream.NewResizable();
        if (pixbuf is null || !pixbuf.SaveToStreamv(output, "png", [], [], null) || !output.Close(null))
        {
            return null;
        }

        var data = new byte[checked((int)output.GetDataSize())];
        Marshal.Copy(output.GetData(), data, 0, data.Length);
        using var stream = new MemoryStream(data);
        return new Bitmap(stream);
    }
}

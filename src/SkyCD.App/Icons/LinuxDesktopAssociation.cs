using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;

namespace SkyCD.App.Icons;

internal static class LinuxDesktopAssociation
{
    private const string Gio = "libgio-2.0.so.0";
    private const string Glib = "libglib-2.0.so.0";
    private const string GObject = "libgobject-2.0.so.0";
    private const string Pixbuf = "libgdk_pixbuf-2.0.so.0";

    internal static IReadOnlyList<string> GetIconNames(string extension)
    {
        if (!OperatingSystem.IsLinux())
        {
            return [];
        }

        try
        {
            var type = g_content_type_guess("file." + extension, 0, 0, out var uncertain);
            try
            {
                return type != 0 && uncertain == 0 ? GetDefaultApplicationIcon(type) : [];
            }
            finally
            {
                g_free(type);
            }
        }
        catch (DllNotFoundException)
        {
            return [];
        }
        catch (EntryPointNotFoundException)
        {
            return [];
        }
    }

    private static IReadOnlyList<string> GetDefaultApplicationIcon(nint type)
    {
        var application = g_app_info_get_default_for_type(type, 0);
        if (application == 0)
        {
            return [];
        }

        try
        {
            var icon = g_app_info_get_icon(application);
            if (icon == 0)
            {
                return [];
            }

            if (g_type_check_instance_is_a(icon, g_themed_icon_get_type()) != 0)
            {
                var names = new List<string>();
                var entries = g_themed_icon_get_names(icon);
                if (entries == 0)
                {
                    return names;
                }

                for (var entry = Marshal.ReadIntPtr(entries); entry != 0; entry = Marshal.ReadIntPtr(entries))
                {
                    if (Marshal.PtrToStringUTF8(entry) is { Length: > 0 } name &&
                        name.IndexOfAny(['/', '\\']) < 0 && name is not "." and not "..")
                    {
                        names.Add(name);
                    }

                    entries += IntPtr.Size;
                }

                return names;
            }

            if (g_type_check_instance_is_a(icon, g_file_icon_get_type()) != 0)
            {
                var path = g_file_get_path(g_file_icon_get_file(icon));
                try
                {
                    return Marshal.PtrToStringUTF8(path) is { Length: > 0 } file ? [file] : [];
                }
                finally
                {
                    g_free(path);
                }
            }

            return [];
        }
        finally
        {
            g_object_unref(application);
        }
    }

    internal static Bitmap? LoadSvg(string path, int pixelSize)
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        var pixbuf = gdk_pixbuf_new_from_file_at_scale(path, pixelSize, pixelSize, 1, 0);
        if (pixbuf == 0)
        {
            return null;
        }

        try
        {
            if (gdk_pixbuf_save_to_bufferv(pixbuf, out var png, out var length, "png", 0, 0, 0) == 0)
            {
                return null;
            }

            try
            {
                var data = new byte[checked((int)length)];
                Marshal.Copy(png, data, 0, data.Length);
                using var stream = new MemoryStream(data);
                return new Bitmap(stream);
            }
            finally
            {
                g_free(png);
            }
        }
        finally
        {
            g_object_unref(pixbuf);
        }
    }

    [DllImport(Gio)]
    private static extern nint g_content_type_guess(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, nint data, nuint length, out int uncertain);

    [DllImport(Gio)]
    private static extern nint g_app_info_get_default_for_type(nint contentType, int mustSupportUris);

    [DllImport(Gio)]
    private static extern nint g_app_info_get_icon(nint application);

    [DllImport(Gio)]
    private static extern nuint g_themed_icon_get_type();

    [DllImport(Gio)]
    private static extern nint g_themed_icon_get_names(nint icon);

    [DllImport(Gio)]
    private static extern nuint g_file_icon_get_type();

    [DllImport(Gio)]
    private static extern nint g_file_icon_get_file(nint icon);

    [DllImport(Gio)]
    private static extern nint g_file_get_path(nint file);

    [DllImport(GObject)]
    private static extern int g_type_check_instance_is_a(nint instance, nuint type);

    [DllImport(GObject)]
    private static extern void g_object_unref(nint instance);

    [DllImport(Glib)]
    private static extern void g_free(nint memory);

    [DllImport(Pixbuf)]
    private static extern nint gdk_pixbuf_new_from_file_at_scale(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int width, int height, int preserveAspectRatio, nint error);

    [DllImport(Pixbuf)]
    private static extern int gdk_pixbuf_save_to_bufferv(
        nint pixbuf, out nint buffer, out nuint length, [MarshalAs(UnmanagedType.LPUTF8Str)] string type,
        nint optionKeys, nint optionValues, nint error);
}

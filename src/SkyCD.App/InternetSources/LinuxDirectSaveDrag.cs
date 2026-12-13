using SkyCD.Presentation.Localization;
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Threading;
using SkyCD.UI.Localization;

namespace SkyCD.App.InternetSources;

/// <summary>Offers XDS through GTK's X11 drag source and cursor handling.</summary>
internal sealed class LinuxDirectSaveDrag(string fileName, Func<string, Task>? save)
{
    private const uint Copy = 1 << 1;
    private const int ConnectAfter = 1;
    private const int ApplicationOwnership = 1;
    private const int DragEventMask = (1 << 2) | (1 << 9); // Pointer motion and button release.
    private const int TargetDataId = 1;
    private const string Gtk = "libgtk-3.so.0";
    private const string Gdk = "libgdk-3.so.0";
    private const string Glib = "libglib-2.0.so.0";
    private const string GObject = "libgobject-2.0.so.0";

    internal static bool IsValidName(string name) =>
        name is not ("" or "." or "..") && !name.Contains('/') && !name.Contains('\0') &&
        Encoding.UTF8.GetByteCount(name) <= 255;

    internal static string? GetLocalPath(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || !uri.IsFile ||
            !value.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
            !(uri.Host.Length == 0 || uri.IsLoopback ||
              string.Equals(uri.Host, Environment.MachineName, StringComparison.OrdinalIgnoreCase)) ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            return null;
        }

        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        return Path.IsPathFullyQualified(path) && !path.Contains('\0') && Path.GetFileName(path).Length > 0
            ? path
            : null;
    }

    public async Task RunAsync(object? avaloniaWindow)
    {
        IntPtr widget;
        IntPtr display;
        try
        {
            display = gtk_init_check(IntPtr.Zero, IntPtr.Zero) != 0 ? gdk_display_get_default() : IntPtr.Zero;
            if (display == IntPtr.Zero || g_type_check_instance_is_a(display, gdk_x11_display_get_type()) == 0)
            {
                throw Unavailable();
            }

            widget = gtk_window_new(0);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            throw Unavailable(ex);
        }

        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? failure = null;
        var directSave = gdk_atom_intern("XdndDirectSave0", 0);
        var text = gdk_atom_intern("text/plain", 0);
        var noDropCursor = gdk_cursor_new_from_name(display, "no-drop");
        var isDrop = false;
        var attempted = false;
        var pumping = false;
        DragEnd onEnd = (_, _, _) => ended.TrySetResult();
        DropPerformed onDrop = (_, _, _) => isDrop = true;
        ActionChanged onActionChanged = (context, action, _) =>
        {
            if (action == 0 && !isDrop)
            {
                SetNoDropCursor(context, noDropCursor);
            }
        };
        DataGet onData = (_, context, selection, info, _, _) =>
        {
            var result = (byte)'E';
            if (save is not null && isDrop && !attempted && info == TargetDataId)
            {
                attempted = true;
                try
                {
                    if (GetLocalPath(ReadDestination(gdk_drag_context_get_source_window(context), directSave, text))
                        is not { } path)
                    {
                        throw new IOException(LocalizationService.Current.Get(AppUiKeys.InternetFileDragUnavailable));
                    }

                    var task = save(path);
                    if (!task.IsCompleted)
                    {
                        var frame = new DispatcherFrame();
                        task.GetAwaiter().OnCompleted(() => frame.Continue = false);
                        Dispatcher.UIThread.PushFrame(frame);
                    }

                    task.GetAwaiter().GetResult();
                    result = (byte)'S';
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            }

            gtk_selection_data_set(selection, gdk_atom_intern("STRING", 0), 8, [result], 1);
        };

        var targets = gtk_target_list_new(IntPtr.Zero, 0);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) =>
        {
            if (pumping)
            {
                return;
            }

            pumping = true;
            try
            {
                for (var i = 0; i < 32 && !ended.Task.IsCompleted && g_main_context_iteration(IntPtr.Zero, 0) != 0; i++)
                {
                }
            }
            finally
            {
                pumping = false;
            }
        };

        try
        {
            gtk_widget_realize(widget);
            g_signal_connect_data(widget, "drag-end", onEnd, IntPtr.Zero, IntPtr.Zero, 0);
            g_signal_connect_data(widget, "drag-data-get", onData, IntPtr.Zero, IntPtr.Zero, 0);
            if (save is not null)
            {
                gtk_target_list_add(targets, directSave, 0, TargetDataId);
            }

            ReleaseAvaloniaPointerGrab(avaloniaWindow);
            var context = gtk_drag_begin_with_coordinates(widget, targets, save is null ? 0 : Copy, 1, IntPtr.Zero, -1, -1);
            if (context == IntPtr.Zero)
            {
                throw Unavailable();
            }

            g_signal_connect_data(context, "drop-performed", onDrop, IntPtr.Zero, IntPtr.Zero, 0);
            g_signal_connect_data(context, "action-changed", onActionChanged, IntPtr.Zero, IntPtr.Zero, ConnectAfter);
            SetNoDropCursor(context, noDropCursor);
            if (save is not null)
            {
                var name = Encoding.UTF8.GetBytes(fileName);
                gdk_property_change(gdk_drag_context_get_source_window(context), directSave, text, 8, 0, name, name.Length);
            }

            gdk_display_flush(display);
            timer.Start();
            await ended.Task;
            if (failure is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
            }
        }
        finally
        {
            timer.Stop();
            gtk_target_list_unref(targets);
            gtk_widget_destroy(widget);
            if (noDropCursor != IntPtr.Zero)
            {
                g_object_unref(noDropCursor);
            }

            GC.KeepAlive(onActionChanged);
            GC.KeepAlive(onEnd);
            GC.KeepAlive(onDrop);
            GC.KeepAlive(onData);
        }
    }

    private static void SetNoDropCursor(IntPtr context, IntPtr cursor)
    {
        if (cursor != IntPtr.Zero)
        {
            // GTK's managed X11 drag uses an ordinary arrow for action zero. Update
            // the active grab to show the theme's no-drop cursor until a target accepts.
            gdk_device_grab(gdk_drag_context_get_device(context), gdk_drag_context_get_source_window(context),
                ApplicationOwnership, 0, DragEventMask, cursor, 0);
        }
    }

    private static void ReleaseAvaloniaPointerGrab(object? window)
    {
        // X11 gives the client that received ButtonPress an implicit grab. GTK uses
        // a separate X connection and cannot replace that grab until Avalonia releases it.
        // Avalonia 12.1 exposes the XID publicly but does not expose its Display connection.
        var platform = window?.GetType().GetField("_platform", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(window);
        if (platform?.GetType().GetProperty("Display")?.GetValue(platform) is not IntPtr display ||
            display == IntPtr.Zero)
        {
            throw Unavailable();
        }

        XUngrabPointer(display, 0);
        XSync(display, 0);
    }

    private static PlatformNotSupportedException Unavailable(Exception? inner = null) =>
        new(LocalizationService.Current.Get(AppUiKeys.InternetFileDragUnavailable), inner);

    private static string ReadDestination(IntPtr window, IntPtr property, IntPtr text)
    {
        var success = gdk_property_get(window, property, text, 0, 16384, 0,
            out var actualType, out var format, out var length, out var data);
        try
        {
            return success != 0 && actualType == text && format == 8 && length is > 0 and < 16384
                ? Marshal.PtrToStringUTF8(data, length) ?? string.Empty
                : string.Empty;
        }
        finally
        {
            g_free(data);
        }
    }

    [DllImport("libX11.so.6", CallingConvention = CallingConvention.Cdecl)]
    private static extern int XUngrabPointer(IntPtr display, nuint time);

    [DllImport("libX11.so.6", CallingConvention = CallingConvention.Cdecl)]
    private static extern int XSync(IntPtr display, int discard);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DragEnd(IntPtr widget, IntPtr context, IntPtr userData);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DropPerformed(IntPtr context, uint time, IntPtr userData);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ActionChanged(IntPtr context, uint action, IntPtr userData);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DataGet(IntPtr widget, IntPtr context, IntPtr selection, uint info, uint time, IntPtr userData);

    [DllImport(Gtk, CallingConvention = CallingConvention.Cdecl)]
    private static extern int gtk_init_check(IntPtr argc, IntPtr argv);

    [DllImport(Gtk, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr gtk_window_new(int type);

    [DllImport(Gtk, CallingConvention = CallingConvention.Cdecl)]
    private static extern void gtk_widget_realize(IntPtr widget);

    [DllImport(Gtk, CallingConvention = CallingConvention.Cdecl)]
    private static extern void gtk_widget_destroy(IntPtr widget);

    [DllImport(Gtk, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr gtk_target_list_new(IntPtr targets, uint size);

    [DllImport(Gtk, CallingConvention = CallingConvention.Cdecl)]
    private static extern void gtk_target_list_add(IntPtr list, IntPtr target, uint flags, uint info);

    [DllImport(Gtk, CallingConvention = CallingConvention.Cdecl)]
    private static extern void gtk_target_list_unref(IntPtr list);

    [DllImport(Gtk, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr gtk_drag_begin_with_coordinates(IntPtr widget, IntPtr targets, uint actions,
        int button, IntPtr triggerEvent, int x, int y);

    [DllImport(Gtk, CallingConvention = CallingConvention.Cdecl)]
    private static extern void gtk_selection_data_set(IntPtr selection, IntPtr type, int format, byte[] data, int length);

    [DllImport(Gdk, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr gdk_display_get_default();

    [DllImport(Gdk, CallingConvention = CallingConvention.Cdecl)]
    private static extern void gdk_display_flush(IntPtr display);

    [DllImport(Gdk, CallingConvention = CallingConvention.Cdecl)]
    private static extern nuint gdk_x11_display_get_type();

    [DllImport(Gdk, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr gdk_atom_intern([MarshalAs(UnmanagedType.LPUTF8Str)] string name, int onlyIfExists);

    [DllImport(Gdk, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr gdk_cursor_new_from_name(IntPtr display, string name);

    [DllImport(Gdk, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr gdk_drag_context_get_device(IntPtr context);

    [DllImport(Gdk, CallingConvention = CallingConvention.Cdecl)]
    private static extern int gdk_device_grab(IntPtr device, IntPtr window, int ownership, int ownerEvents,
        int eventMask, IntPtr cursor, uint time);

    [DllImport(Gdk, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr gdk_drag_context_get_source_window(IntPtr context);

    [DllImport(Gdk, CallingConvention = CallingConvention.Cdecl)]
    private static extern void gdk_property_change(IntPtr window, IntPtr property, IntPtr type,
        int format, int mode, byte[] data, int length);

    [DllImport(Gdk, CallingConvention = CallingConvention.Cdecl)]
    private static extern int gdk_property_get(IntPtr window, IntPtr property, IntPtr type, nuint offset,
        nuint length, int delete, out IntPtr actualType, out int format, out int actualLength, out IntPtr data);

    [DllImport(Glib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int g_main_context_iteration(IntPtr context, int mayBlock);

    [DllImport(Glib, CallingConvention = CallingConvention.Cdecl)]
    private static extern void g_free(IntPtr memory);

    [DllImport(GObject, CallingConvention = CallingConvention.Cdecl)]
    private static extern void g_object_unref(IntPtr instance);

    [DllImport(GObject, CallingConvention = CallingConvention.Cdecl)]
    private static extern int g_type_check_instance_is_a(IntPtr instance, nuint type);

    [DllImport(GObject, CallingConvention = CallingConvention.Cdecl)]
    private static extern nuint g_signal_connect_data(IntPtr instance, string name, Delegate callback,
        IntPtr data, IntPtr destroyData, int flags);
}

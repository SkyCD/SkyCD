using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace SkyCD.App.InternetSources;

/// <summary>Exposes an AppKit file promise to Finder and other macOS drop targets.</summary>
[SupportedOSPlatform("macos")]
internal sealed class MacFilePromiseDrag(string name, Func<string, Task> save, Action<Exception> reportFailure)
{
    private readonly string fileName = name;
    private readonly Func<string, Task> saveFile = save;
    private readonly Action<Exception> onFailure = reportFailure;

    private const nuint Copy = 1;
    private const nuint LeftMouseDragged = 6;
    private static readonly ConcurrentDictionary<IntPtr, MacFilePromiseDrag> Sources = new();
    private static readonly Lazy<IntPtr> SourceClass = new(CreateSourceClass);
    private static readonly Lazy<IntPtr> FileQueue = new(() => Send(Class("NSOperationQueue"), Sel("new")));
    private static readonly SourceMaskCallback Mask = (_, _, _, _) => Copy;
    private static readonly EndCallback End = EndDrag;
    private static readonly NameCallback FileName = GetFileName;
    private static readonly QueueCallback Queue = (_, _, _) => FileQueue.Value;
    private static readonly WriteCallback Write = WriteFile;
    private static readonly DeallocCallback Dealloc = ReleaseSource;
    private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal static bool IsValidName(string value) =>
        value is not ("" or "." or "..") && !value.Contains('/') && !value.Contains('\0') &&
        System.Text.Encoding.UTF8.GetByteCount(value) <= 255;

    public Task RunAsync(IntPtr window)
    {
        var app = Send(Class("NSApplication"), Sel("sharedApplication"));
        var evt = Send(app, Sel("currentEvent"));
        var view = Send(window, Sel("contentView"));
        if (evt == IntPtr.Zero || view == IntPtr.Zero || (nuint)Send(evt, Sel("type")) != LeftMouseDragged)
        {
            throw new InvalidOperationException("AppKit could not start a file drag from the current mouse event.");
        }

        var source = Send(SourceClass.Value, Sel("new"));
        Sources.TryAdd(source, this);
        IntPtr provider = IntPtr.Zero;
        IntPtr item = IntPtr.Zero;
        try
        {
            provider = NewFilePromise(source);
            item = Send(Send(Class("NSDraggingItem"), Sel("alloc")), Sel("initWithPasteboardWriter:"), provider);
            if (item == IntPtr.Zero)
            {
                throw new InvalidOperationException("AppKit could not create the file drag item.");
            }

            var workspace = Send(Class("NSWorkspace"), Sel("sharedWorkspace"));
            var icon = Send(workspace, Sel("iconForFileType:"), Text(Path.GetExtension(fileName).TrimStart('.')));
            var location = SendPoint(evt, Sel("locationInWindow"));
            location = ConvertPoint(view, Sel("convertPoint:fromView:"), location, IntPtr.Zero);
            SetDraggingFrame(item, Sel("setDraggingFrame:contents:"), new(location.X - 16, location.Y - 16, 32, 32), icon);
            var items = Send(Class("NSArray"), Sel("arrayWithObject:"), item);
            if (Send(view, Sel("beginDraggingSessionWithItems:event:source:"), items, evt, source) == IntPtr.Zero)
            {
                throw new InvalidOperationException("AppKit could not start the file drag session.");
            }

            return ended.Task;
        }
        finally
        {
            Release(item);
            Release(provider);
            Release(source);
        }
    }

    private static IntPtr NewFilePromise(IntPtr source)
    {
        var provider = Send(Send(Class("NSFilePromiseProvider"), Sel("alloc")), Sel("initWithFileType:delegate:"),
            Text("public.data"), source);
        if (provider == IntPtr.Zero)
        {
            throw new InvalidOperationException("AppKit could not create a file promise.");
        }

        // A consumer may resolve the promise after the dragging session has ended.
        objc_setAssociatedObject(provider, Sel("skycdFilePromiseDelegate"), source, 1);
        return provider;
    }

    private static IntPtr CreateSourceClass()
    {
        var type = objc_allocateClassPair(Class("NSObject"), "SkyCDFilePromiseDragSource", 0);
        if (type == IntPtr.Zero)
        {
            throw new InvalidOperationException("AppKit could not register the file promise source.");
        }

        try
        {
            AddMethod(type, "draggingSession:sourceOperationMaskForDraggingContext:", Mask, "Q@:@q");
            AddMethod(type, "draggingSession:endedAtPoint:operation:", End, "v@:@{CGPoint=dd}Q");
            AddMethod(type, "filePromiseProvider:fileNameForType:", FileName, "@@:@@");
            AddMethod(type, "operationQueueForFilePromiseProvider:", Queue, "@@:@");
            AddMethod(type, "filePromiseProvider:writePromiseToURL:completionHandler:", Write, "v@:@@@?");
            AddMethod(type, "dealloc", Dealloc, "v@:");
        }
        catch
        {
            objc_disposeClassPair(type);
            throw;
        }

        objc_registerClassPair(type);
        return type;
    }

    private static void AddMethod(IntPtr type, string selector, Delegate implementation, string encoding)
    {
        if (class_addMethod(type, Sel(selector), Marshal.GetFunctionPointerForDelegate(implementation), encoding) == 0)
        {
            throw new InvalidOperationException("AppKit could not register a file promise callback.");
        }
    }

    private static void EndDrag(IntPtr self, IntPtr command, IntPtr session, NativePoint location, nuint operation)
    {
        if (Sources.TryGetValue(self, out var source))
        {
            source.ended.TrySetResult();
        }
    }

    private static IntPtr GetFileName(IntPtr self, IntPtr command, IntPtr provider, IntPtr fileType) =>
        Sources.TryGetValue(self, out var source) ? Text(source.fileName) : IntPtr.Zero;

    private static void WriteFile(IntPtr self, IntPtr command, IntPtr provider, IntPtr url, IntPtr completion)
    {
        Exception? error = null;
        var nativeError = IntPtr.Zero;
        try
        {
            if (!Sources.TryGetValue(self, out var source))
            {
                throw new IOException("The file promise source is unavailable.");
            }

            nativeError = MacFilePromiseCoordinator.Write(url, path =>
                Dispatcher.UIThread.InvokeAsync(() => source.saveFile(path)).GetAwaiter().GetResult(), out error);
        }
        catch (Exception ex)
        {
            error = ex;
        }

        if (error is not null && nativeError == IntPtr.Zero)
        {
            nativeError = Send(Class("NSError"), Sel("errorWithDomain:code:userInfo:"), Text("NSCocoaErrorDomain"),
                (IntPtr)(error is OperationCanceledException ? 3072 : 512), IntPtr.Zero);
        }

        MacFilePromiseCoordinator.Complete(completion, nativeError);
        if (error is not null && Sources.TryGetValue(self, out var failedSource))
        {
            Dispatcher.UIThread.Post(() => failedSource.onFailure(error));
        }
    }

    private static void ReleaseSource(IntPtr self, IntPtr command)
    {
        Sources.TryRemove(self, out _);
        var source = new ObjCSuper(self, Class("NSObject"));
        SendSuper(ref source, command);
    }

    internal static IntPtr Class(string name) => objc_getClass(name);
    internal static IntPtr Sel(string name) => sel_registerName(name);
    internal static IntPtr Text(string value) => SendString(Class("NSString"), Sel("stringWithUTF8String:"), value);
    internal static void Release(IntPtr value) => Send(value, Sel("release"));

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativePoint(double X, double Y);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeRect(double X, double Y, double Width, double Height);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct ObjCSuper(IntPtr Receiver, IntPtr SuperClass);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nuint SourceMaskCallback(IntPtr self, IntPtr command, IntPtr session, nint context);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void EndCallback(IntPtr self, IntPtr command, IntPtr session, NativePoint point, nuint operation);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr NameCallback(IntPtr self, IntPtr command, IntPtr provider, IntPtr fileType);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr QueueCallback(IntPtr self, IntPtr command, IntPtr provider);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void WriteCallback(IntPtr self, IntPtr command, IntPtr provider, IntPtr url, IntPtr completion);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DeallocCallback(IntPtr self, IntPtr command);

    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    [DllImport(ObjC)]
    private static extern IntPtr objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(ObjC)]
    private static extern IntPtr sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(ObjC)]
    private static extern IntPtr objc_allocateClassPair(IntPtr baseClass, string name, nuint extraBytes);

    [DllImport(ObjC)]
    private static extern void objc_registerClassPair(IntPtr type);

    [DllImport(ObjC)]
    private static extern void objc_disposeClassPair(IntPtr type);

    [DllImport(ObjC)]
    private static extern byte class_addMethod(IntPtr type, IntPtr selector, IntPtr implementation, string encoding);

    [DllImport(ObjC)]
    private static extern void objc_setAssociatedObject(IntPtr target, IntPtr key, IntPtr value, nuint policy);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    internal static extern IntPtr Send(IntPtr target, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    internal static extern IntPtr Send(IntPtr target, IntPtr selector, IntPtr arg1);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr target, IntPtr selector, IntPtr arg1, IntPtr arg2);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr target, IntPtr selector, IntPtr arg1, IntPtr arg2, IntPtr arg3);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendString(IntPtr target, IntPtr selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern NativePoint SendPoint(IntPtr target, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern NativePoint ConvertPoint(IntPtr target, IntPtr selector, NativePoint point, IntPtr fromView);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SetDraggingFrame(IntPtr target, IntPtr selector, NativeRect frame, IntPtr image);

    [DllImport(ObjC, EntryPoint = "objc_msgSendSuper")]
    private static extern void SendSuper(ref ObjCSuper target, IntPtr selector);
}

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using static SkyCD.App.InternetSources.MacFilePromiseDrag;

namespace SkyCD.App.InternetSources;

/// <summary>Coordinates the AppKit promise write on the provider's operation queue.</summary>
[SupportedOSPlatform("macos")]
internal static class MacFilePromiseCoordinator
{
    private const string SystemLibrary = "/usr/lib/libSystem.B.dylib";
    private const int BlockInvokeOffset = 16;
    private static readonly Lazy<IntPtr> BlockClass = new(() =>
        NativeLibrary.GetExport(NativeLibrary.Load(SystemLibrary), "_NSConcreteStackBlock"));

    internal static IntPtr Write(IntPtr url, Action<string> save, out Exception? error)
    {
        Exception? writeError = null;
        var invoked = false;
        BlockCallback accessor = (_, targetUrl) =>
        {
            invoked = true;
            try
            {
                var path = Marshal.PtrToStringUTF8(Send(Send(targetUrl, Sel("path")), Sel("UTF8String")));
                if (path is null || !Path.IsPathFullyQualified(path))
                {
                    throw new IOException("AppKit did not supply an absolute file destination.");
                }

                save(path);
            }
            catch (Exception ex)
            {
                writeError = ex;
            }
        };

        // This accessor runs synchronously. Its block and descriptor are valid for the
        // duration of coordinateWritingItemAtURL:options:error:byAccessor:.
        var block = Marshal.AllocHGlobal(Marshal.SizeOf<BlockLiteral>());
        var descriptor = Marshal.AllocHGlobal(IntPtr.Size * 2);
        var coordinator = Send(Class("NSFileCoordinator"), Sel("new"));
        try
        {
            Marshal.WriteIntPtr(descriptor, IntPtr.Zero);
            Marshal.WriteIntPtr(descriptor, IntPtr.Size, (IntPtr)Marshal.SizeOf<BlockLiteral>());
            Marshal.StructureToPtr(new BlockLiteral(BlockClass.Value, 0, 0,
                Marshal.GetFunctionPointerForDelegate(accessor), descriptor), block, fDeleteOld: false);
            Coordinate(coordinator, Sel("coordinateWritingItemAtURL:options:error:byAccessor:"),
                url, 0, out var nativeError, block);
            error = writeError;
            if (nativeError != IntPtr.Zero || !invoked)
            {
                var description = Marshal.PtrToStringUTF8(
                    Send(Send(nativeError, Sel("localizedDescription")), Sel("UTF8String")));
                error ??= new IOException(description ?? "AppKit could not coordinate the destination write.");
            }

            return nativeError;
        }
        finally
        {
            Release(coordinator);
            Marshal.FreeHGlobal(descriptor);
            Marshal.FreeHGlobal(block);
            GC.KeepAlive(accessor);
        }
    }

    internal static void Complete(IntPtr completion, IntPtr error)
    {
        var invoke = Marshal.ReadIntPtr(completion, BlockInvokeOffset);
        Marshal.GetDelegateForFunctionPointer<BlockCallback>(invoke)(completion, error);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct BlockLiteral(IntPtr Class, int Flags, int Reserved, IntPtr Invoke, IntPtr Descriptor);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void BlockCallback(IntPtr block, IntPtr argument);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void Coordinate(IntPtr receiver, IntPtr selector, IntPtr url, nuint options,
        out IntPtr error, IntPtr accessor);
}

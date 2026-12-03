using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SkyCD.App;

internal static class CliStdIo
{
    private const uint AttachParentProcess = 0xFFFFFFFF;
    private static readonly TextWriter fallbackOut = TextWriter.Null;
    private static readonly TextWriter fallbackError = TextWriter.Null;

    public static void EnsureConsoleAttached()
    {
        if (!OperatingSystem.IsWindows()
            || HasUsableStdHandle(StandardHandle.Output)
            || HasUsableStdHandle(StandardHandle.Error))
        {
            return;
        }

        AttachConsole(AttachParentProcess);
    }

    public static TextWriter CreateOutputWriter() => OperatingSystem.IsWindows()
        ? CreateWriter(StandardHandle.Output, fallbackOut)
        : Console.Out;

    public static TextWriter CreateErrorWriter() => OperatingSystem.IsWindows()
        ? CreateWriter(StandardHandle.Error, fallbackError)
        : Console.Error;

    private static TextWriter CreateWriter(StandardHandle handle, TextWriter fallback)
    {
        var stdHandle = GetStdHandle((int)handle);
        if (stdHandle == IntPtr.Zero || stdHandle == InvalidHandleValue)
        {
            return fallback;
        }

        try
        {
            var safeHandle = new SafeFileHandle(stdHandle, ownsHandle: false);
            var stream = new FileStream(safeHandle, FileAccess.Write);
            return TextWriter.Synchronized(
                new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
                {
                    AutoFlush = true
                });
        }
        catch
        {
            return fallback;
        }
    }

    private static bool HasUsableStdHandle(StandardHandle handle)
    {
        var stdHandle = GetStdHandle((int)handle);
        return stdHandle != IntPtr.Zero && stdHandle != InvalidHandleValue;
    }

    private static readonly IntPtr InvalidHandleValue = new(-1);

    private enum StandardHandle
    {
        Output = -11,
        Error = -12
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint dwProcessId);
}

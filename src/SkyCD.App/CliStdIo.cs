using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SkyCD.App;

internal static class CliStdIo
{
    private const uint AttachParentProcess = 0xFFFFFFFF;

    public static bool TryAttachWindowsConsole()
    {
        return OperatingSystem.IsWindows()
            && (HasUsableStdHandle(StandardHandle.Output)
                || HasUsableStdHandle(StandardHandle.Error)
                || AttachConsole(AttachParentProcess));
    }

    public static TextWriter CreateOutputWriter() => OperatingSystem.IsWindows()
        ? CreateWriter(Console.OpenStandardOutput(), Console.IsOutputRedirected)
        : Console.Out;

    public static TextWriter CreateErrorWriter() => OperatingSystem.IsWindows()
        ? CreateWriter(Console.OpenStandardError(), Console.IsErrorRedirected)
        : Console.Error;

    private static TextWriter CreateWriter(Stream stream, bool redirected)
    {
        if (stream == Stream.Null)
        {
            return TextWriter.Null;
        }

        var encoding = redirected ? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false) : Console.OutputEncoding;
        return TextWriter.Synchronized(new StreamWriter(stream, encoding)
        {
            AutoFlush = true
        });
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

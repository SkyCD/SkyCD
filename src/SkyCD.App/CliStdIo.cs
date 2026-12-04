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
            && (GetFileType(GetStdHandle((int)StandardHandle.Output)) != 0
                || GetFileType(GetStdHandle((int)StandardHandle.Error)) != 0
                || AttachConsole(AttachParentProcess));
    }

    public static TextWriter CreateOutputWriter() => OperatingSystem.IsWindows()
        ? CreateWriter(StandardHandle.Output, Console.OpenStandardOutput)
        : Console.Out;

    public static TextWriter CreateErrorWriter() => OperatingSystem.IsWindows()
        ? CreateWriter(StandardHandle.Error, Console.OpenStandardError)
        : Console.Error;

    private static TextWriter CreateWriter(StandardHandle handle, Func<Stream> openRedirectedStream)
    {
        var standardHandle = GetStdHandle((int)handle);
        if (GetConsoleMode(standardHandle, out _))
        {
            return TextWriter.Synchronized(new WindowsConsoleWriter(standardHandle));
        }

        var stream = openRedirectedStream();
        if (stream == Stream.Null)
        {
            return TextWriter.Null;
        }

        return TextWriter.Synchronized(new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true
        });
    }

    private sealed class WindowsConsoleWriter(IntPtr handle) : TextWriter
    {
        public override Encoding Encoding => Encoding.Unicode;

        public override void Write(char value) => Write(value.ToString());

        public override void Write(string? value)
        {
            while (!string.IsNullOrEmpty(value))
            {
                var chunk = value.Length > 8192 ? value[..8192] : value;
                if (!WriteConsole(handle, chunk, chunk.Length, out var written, IntPtr.Zero) || written == 0)
                {
                    throw new IOException("Unable to write to the Windows console.", Marshal.GetHRForLastWin32Error());
                }

                value = value[written..];
            }
        }
    }

    private enum StandardHandle
    {
        Output = -11,
        Error = -12
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll")]
    private static extern uint GetFileType(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern bool GetConsoleMode(IntPtr handle, out uint mode);

    [DllImport("kernel32.dll", EntryPoint = "WriteConsoleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WriteConsole(IntPtr handle, string buffer, int length, out int charsWritten, IntPtr reserved);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint dwProcessId);
}

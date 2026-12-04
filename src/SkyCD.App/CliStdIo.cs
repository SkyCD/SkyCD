using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SkyCD.App;

internal static class CliStdIo
{
    private const uint AttachParentProcess = 0xFFFFFFFF;

    public static bool TryAttachWindowsConsole()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        return GetConsoleOutputCP() != 0
            || GetFileType(GetStdHandle((int)StandardHandle.Output)) != 0
            || GetFileType(GetStdHandle((int)StandardHandle.Error)) != 0
            || AttachConsole(AttachParentProcess)
            || TryAttachConEmuConsole();
    }

    private static bool TryAttachConEmuConsole()
    {
        // ConEmu supplies the console server PID even when the immediate parent cannot be attached.
        if (!int.TryParse(Environment.GetEnvironmentVariable("ConEmuServerPID"), out var serverPid) || serverPid <= 0)
        {
            return false;
        }

        try
        {
            using var server = Process.GetProcessById(serverPid);
            return (server.ProcessName.Equals("ConEmuC", StringComparison.OrdinalIgnoreCase)
                    || server.ProcessName.Equals("ConEmuC64", StringComparison.OrdinalIgnoreCase))
                && AttachConsole((uint)serverPid);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    public static TextWriter CreateOutputWriter() => OperatingSystem.IsWindows()
        ? CreateWriter(StandardHandle.Output, Console.OpenStandardOutput)
        : Console.Out;

    public static TextWriter CreateErrorWriter() => OperatingSystem.IsWindows()
        ? CreateWriter(StandardHandle.Error, Console.OpenStandardError)
        : Console.Error;

    public static void ShowConsoleUnavailable()
    {
        const uint errorIcon = 0x10;
        MessageBox(
            IntPtr.Zero,
            "SkyCD processed the command, but could not display its output. Run it from a terminal that allows SkyCD to attach, or pipe the output to another command, such as more.",
            "SkyCD command output unavailable",
            errorIcon);
    }

    private static TextWriter CreateWriter(StandardHandle handle, Func<Stream> openRedirectedStream)
    {
        var standardHandle = GetStdHandle((int)handle);
        if (GetConsoleMode(standardHandle, out _))
        {
            return TextWriter.Synchronized(new WindowsConsoleWriter(new SafeFileHandle(standardHandle, ownsHandle: false)));
        }

        var stream = openRedirectedStream();
        if (stream == Stream.Null)
        {
            var consoleHandle = OpenConsoleOutput("CONOUT$", 0xc0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (consoleHandle.IsInvalid)
            {
                consoleHandle.Dispose();
                return TextWriter.Null;
            }

            return TextWriter.Synchronized(new WindowsConsoleWriter(consoleHandle));
        }

        return TextWriter.Synchronized(new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true
        });
    }

    private sealed class WindowsConsoleWriter(SafeFileHandle handle) : TextWriter
    {
        public override Encoding Encoding => Encoding.Unicode;

        public override void Write(char value) => Write(value.ToString());

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                handle.Dispose();
            }

            base.Dispose(disposing);
        }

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
    private static extern bool WriteConsole(SafeFileHandle handle, string buffer, int length, out int charsWritten, IntPtr reserved);

    [DllImport("kernel32.dll")]
    private static extern uint GetConsoleOutputCP();

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle OpenConsoleOutput(string fileName, uint access, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint dwProcessId);

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string caption, uint type);
}

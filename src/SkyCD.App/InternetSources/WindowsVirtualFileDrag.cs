using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace SkyCD.App.InternetSources;

/// <summary>Offers an Explorer virtual file with contents supplied only during the drop.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsVirtualFileDrag(string fileName, Func<string, Task> download)
{
    internal const int FormatUnavailable = unchecked((int)0x80040064);
    private const int DragDropSDoDrop = 0x00040100;
    private const int DragDropSCancel = 0x00040101;
    private const int DragDropSUseDefaultCursors = 0x00040102;
    private const int LeftButton = 1;
    private const int Copy = 1;
    private const uint ShareDenyNone = 0x40;

    internal static bool IsValidName(string name) =>
        name.Length is > 0 and < 260 && name is not "." and not ".." &&
        name[^1] is not '.' and not ' ' && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    public void Run()
    {
        var source = new DropSource();
        var data = new WindowsVirtualFileData(fileName, source, DownloadFile);
        Marshal.ThrowExceptionForHR(OleInitialize(IntPtr.Zero));
        try
        {
            var hr = DoDragDrop(data, source, Copy, out _);
            if (data.Failure is { } failure)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
            }

            Marshal.ThrowExceptionForHR(hr);
        }
        finally
        {
            OleUninitialize();
        }
    }

    internal IntPtr DownloadFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"skycd-drop-{Guid.NewGuid():N}");
        try
        {
            var task = download(path);
            if (!task.IsCompleted)
            {
                var frame = new DispatcherFrame();
                task.GetAwaiter().OnCompleted(() => frame.Continue = false);
                Dispatcher.UIThread.PushFrame(frame);
            }

            task.GetAwaiter().GetResult();

            // Delete-on-release delegates lifetime to the receiver if it retains the stream.
            const uint deleteOnRelease = 0x04000000;
            Marshal.ThrowExceptionForHR(
                SHCreateStreamOnFileEx(path, ShareDenyNone | deleteOnRelease, 0, false, IntPtr.Zero, out var stream));
            return stream;
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int OleInitialize(IntPtr reserved);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void OleUninitialize();

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int DoDragDrop(
        [MarshalAs(UnmanagedType.Interface)] IDataObject data,
        [MarshalAs(UnmanagedType.Interface)] IWindowsVirtualFileDropSource source,
        int allowedEffects, out int effect);

    [DllImport("shlwapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SHCreateStreamOnFileEx(string path, uint mode, uint attributes,
        [MarshalAs(UnmanagedType.Bool)] bool create, IntPtr template, out IntPtr stream);

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    internal sealed class DropSource : IWindowsVirtualFileDropSource
    {
        public bool Dropping { get; private set; }

        public int QueryContinueDrag(bool escapePressed, int keyState)
        {
            if (escapePressed)
            {
                Dropping = false;
                return DragDropSCancel;
            }

            Dropping = (keyState & LeftButton) == 0;
            return Dropping ? DragDropSDoDrop : 0;
        }

        public int GiveFeedback(int effect) => DragDropSUseDefaultCursors;
    }
}

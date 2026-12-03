using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading.Tasks;
using SkyCD.App.InternetSources;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class WindowsVirtualFileDragTests
{
    [WindowsFact]
    public void ShellCanInspectFormatsBeforeDropWithoutStartingTransfer()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var source = new WindowsVirtualFileDrag.DropSource();
        var reads = 0;
        var data = new WindowsVirtualFileData("internet-file.txt", source, () =>
        {
            reads++;
            return IntPtr.Zero;
        });
        var formats = new FORMATETC[2];
        Assert.Equal(0, data.EnumFormatEtc(DATADIR.DATADIR_GET).Next(formats.Length, formats, [0]));
        var contents = Assert.Single(formats, format => format.tymed == TYMED.TYMED_ISTREAM);
        Assert.Equal(0, data.QueryGetData(ref contents));

        source.QueryContinueDrag(escapePressed: false, keyState: 1);
        Assert.Throws<COMException>(() =>
        {
            if (OperatingSystem.IsWindows())
            {
                data.GetData(ref contents, out _);
            }
        });
        Assert.Equal(0, reads);

        source.QueryContinueDrag(escapePressed: false, keyState: 0);
        data.GetData(ref contents, out var medium);
        Assert.Equal(TYMED.TYMED_ISTREAM, medium.tymed);
        Assert.Equal(1, reads);
    }

    [WindowsFact]
    public void ShellStreamsReuseTheDownloadAndDisposingTheDragRemovesItsStagingFile()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        byte[] expected = [0x00, 0x7f, 0xff];
        string? stagedPath = null;
        var downloads = 0;
        using var drag = new WindowsVirtualFileDrag("internet-file.txt", path =>
        {
            downloads++;
            stagedPath = path;
            File.WriteAllBytes(path, expected);
            return Task.CompletedTask;
        });
        var pointer = drag.DownloadFile();
        try
        {
            var wrapper = Marshal.GetObjectForIUnknown(pointer);
            try
            {
                // A native COM wrapper queries interfaces on a cast. Its managed runtime type is __ComObject.
                var stream = (IStream)wrapper;
                stream.Stat(out var stat, 1);
                Assert.Equal(expected.Length, stat.cbSize);
                var actual = new byte[expected.Length];
                stream.Read(actual, actual.Length, IntPtr.Zero);
                Assert.Equal(expected, actual);
            }
            finally
            {
                Marshal.FinalReleaseComObject(wrapper);
            }
        }
        finally
        {
            Marshal.Release(pointer);
        }

        var anotherStream = drag.DownloadFile();
        Marshal.Release(anotherStream);
        Assert.Equal(1, downloads);
        Assert.NotNull(stagedPath);
        drag.Dispose();
        Assert.False(File.Exists(stagedPath));
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            Skip = OperatingSystem.IsWindows() ? null : "Requires Windows OLE.";
        }
    }
}

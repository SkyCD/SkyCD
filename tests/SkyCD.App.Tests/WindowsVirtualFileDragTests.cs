using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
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
    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            Skip = OperatingSystem.IsWindows() ? null : "Requires Windows OLE.";
        }
    }
}

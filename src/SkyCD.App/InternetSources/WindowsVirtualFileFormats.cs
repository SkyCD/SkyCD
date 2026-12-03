using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace SkyCD.App.InternetSources;

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
internal sealed class WindowsVirtualFileFormats(FORMATETC[] formats, int position = 0) : IEnumFORMATETC
{
    public int Next(int count, FORMATETC[] result, int[]? fetched)
    {
        var copied = Math.Min(count, formats.Length - position);
        Array.Copy(formats, position, result, 0, copied);
        position += copied;
        if (fetched is { Length: > 0 })
        {
            fetched[0] = copied;
        }

        return copied == count ? 0 : 1;
    }

    public int Skip(int count)
    {
        var skipped = Math.Min(count, formats.Length - position);
        position += skipped;
        return skipped == count ? 0 : 1;
    }

    public int Reset()
    {
        position = 0;
        return 0;
    }

    public void Clone(out IEnumFORMATETC clone) => clone = new WindowsVirtualFileFormats(formats, position);
}

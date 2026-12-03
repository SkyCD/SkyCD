using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using System.Text;

namespace SkyCD.App.InternetSources;

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
[SupportedOSPlatform("windows")]
internal sealed class WindowsVirtualFileData(
    string fileName, WindowsVirtualFileDrag.DropSource source, Func<IntPtr> openContents) : IDataObject
{
    private const int NotImplemented = unchecked((int)0x80004001);
    private const int AdviseNotSupported = unchecked((int)0x80040003);
    private const int DescriptorSize = 592;
    private const int NameOffset = 72;
    private static readonly short DescriptorFormat = RegisterFormat("FileGroupDescriptorW");
    private static readonly short ContentsFormat = RegisterFormat("FileContents");

    public Exception? Failure { get; private set; }

    public int QueryGetData(ref FORMATETC format) =>
        format.dwAspect == DVASPECT.DVASPECT_CONTENT &&
        (format.cfFormat == DescriptorFormat && format.lindex == -1 && format.tymed.HasFlag(TYMED.TYMED_HGLOBAL) ||
         format.cfFormat == ContentsFormat && format.lindex == 0 && format.tymed.HasFlag(TYMED.TYMED_ISTREAM))
            ? 0
            : WindowsVirtualFileDrag.FormatUnavailable;

    public void GetData(ref FORMATETC format, out STGMEDIUM medium)
    {
        Marshal.ThrowExceptionForHR(QueryGetData(ref format));
        if (format.cfFormat == DescriptorFormat)
        {
            medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = CreateDescriptor() };
            return;
        }

        if (!source.Dropping || Failure is not null)
        {
            Marshal.ThrowExceptionForHR(WindowsVirtualFileDrag.FormatUnavailable);
        }

        try
        {
            medium = new STGMEDIUM { tymed = TYMED.TYMED_ISTREAM, unionmember = openContents() };
        }
        catch (Exception ex)
        {
            Failure = ex;
            throw;
        }
    }

    public IEnumFORMATETC EnumFormatEtc(DATADIR direction)
    {
        if (direction != DATADIR.DATADIR_GET)
        {
            Marshal.ThrowExceptionForHR(NotImplemented);
        }

        FORMATETC[] formats =
        [
            new() { cfFormat = DescriptorFormat, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL },
            new() { cfFormat = ContentsFormat, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = 0, tymed = TYMED.TYMED_ISTREAM },
        ];
        return new WindowsVirtualFileFormats(formats);
    }

    private IntPtr CreateDescriptor()
    {
        const int fileCountSize = sizeof(uint);
        var bytes = new byte[fileCountSize + DescriptorSize];
        bytes[0] = 1;
        bytes[fileCountSize + 3] = 0x80; // FD_UNICODE
        Encoding.Unicode.GetBytes(fileName.AsSpan(), bytes.AsSpan(fileCountSize + NameOffset));

        var memory = GlobalAlloc(2, (nuint)bytes.Length);
        if (memory == IntPtr.Zero)
        {
            throw new OutOfMemoryException();
        }

        var address = GlobalLock(memory);
        if (address == IntPtr.Zero)
        {
            GlobalFree(memory);
            throw new OutOfMemoryException();
        }

        try
        {
            Marshal.Copy(bytes, 0, address, bytes.Length);
        }
        finally
        {
            GlobalUnlock(memory);
        }

        return memory;
    }

    public int GetCanonicalFormatEtc(ref FORMATETC input, out FORMATETC output)
    {
        output = default;
        return NotImplemented;
    }

    public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => Marshal.ThrowExceptionForHR(NotImplemented);

    public void SetData(ref FORMATETC format, ref STGMEDIUM medium, bool release) => Marshal.ThrowExceptionForHR(NotImplemented);

    public int DAdvise(ref FORMATETC format, ADVF flags, IAdviseSink sink, out int connection)
    {
        connection = 0;
        return AdviseNotSupported;
    }

    public void DUnadvise(int connection) => Marshal.ThrowExceptionForHR(AdviseNotSupported);

    public int EnumDAdvise(out IEnumSTATDATA? enumerator)
    {
        enumerator = null;
        return AdviseNotSupported;
    }

    private static short RegisterFormat(string name)
    {
        var value = RegisterClipboardFormat(name);
        if (value == 0)
        {
            throw new System.ComponentModel.Win32Exception();
        }

        return unchecked((short)value);
    }

    [DllImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterClipboardFormat(string name);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GlobalAlloc(uint flags, nuint bytes);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GlobalLock(IntPtr memory);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GlobalUnlock(IntPtr memory);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GlobalFree(IntPtr memory);
}

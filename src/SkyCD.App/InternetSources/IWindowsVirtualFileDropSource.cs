using System.Runtime.InteropServices;

namespace SkyCD.App.InternetSources;

[ComVisible(true)]
[Guid("00000121-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IWindowsVirtualFileDropSource
{
    [PreserveSig]
    int QueryContinueDrag([MarshalAs(UnmanagedType.Bool)] bool escapePressed, int keyState);

    [PreserveSig]
    int GiveFeedback(int effect);
}

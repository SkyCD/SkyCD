using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace SkyCD.App;

[SupportedOSPlatform("windows")]
internal static class WindowsProcessIntegrity
{
    private const int TokenIntegrityLevel = 25;
    private const int MediumIntegrityRid = 0x2000;

    internal static bool IsBelowMedium()
    {
        using var identity = WindowsIdentity.GetCurrent();
        GetTokenInformation(identity.AccessToken, TokenIntegrityLevel, IntPtr.Zero, 0, out var size);
        if (size <= 0) return false;

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!GetTokenInformation(identity.AccessToken, TokenIntegrityLevel, buffer, size, out _))
                return false;

            var sid = new SecurityIdentifier(Marshal.ReadIntPtr(buffer)).Value;
            return int.TryParse(sid.AsSpan(sid.LastIndexOf('-') + 1), out var rid) && rid < MediumIntegrityRid;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("advapi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(
        Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token, int informationClass, IntPtr information,
        int informationLength, out int returnLength);
}

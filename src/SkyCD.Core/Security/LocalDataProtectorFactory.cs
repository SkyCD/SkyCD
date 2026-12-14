using System;
using System.Runtime.InteropServices;

namespace SkyCD.Core.Security;

public static class LocalDataProtectorFactory
{
    public static ILocalDataProtector Create() => Create(
        OperatingSystem.IsWindows() ? OSPlatform.Windows :
        OperatingSystem.IsMacOS() ? OSPlatform.OSX :
        OperatingSystem.IsLinux() ? OSPlatform.Linux : OSPlatform.Create("Unsupported"));

    internal static ILocalDataProtector Create(OSPlatform platform)
    {
        if (platform == OSPlatform.Windows)
            return new WindowsLocalDataProtector();
        if (platform == OSPlatform.OSX)
            return new KeyringLocalDataProtector(new MacOSLocalKeyStore());
        if (platform == OSPlatform.Linux)
            return new KeyringLocalDataProtector(new LinuxLocalKeyStore());
        throw new SecureStorageUnavailableException();
    }
}

using System;
using System.Security.Cryptography;

namespace SkyCD.Core.Security;

/// <summary>Windows DPAPI encryption bound to the current OS user, without an application-managed key.</summary>
internal sealed class WindowsLocalDataProtector : ILocalDataProtector
{
    public byte[] Protect(byte[] plaintext, byte[] purpose)
    {
        if (!OperatingSystem.IsWindows())
            throw new SecureStorageUnavailableException();
        try { return ProtectedData.Protect(plaintext, purpose, DataProtectionScope.CurrentUser); }
        catch (CryptographicException) { throw new SecureStorageUnavailableException(); }
    }

    public byte[] Unprotect(byte[] ciphertext, byte[] purpose)
    {
        if (!OperatingSystem.IsWindows())
            throw new SecureStorageUnavailableException();
        return ProtectedData.Unprotect(ciphertext, purpose, DataProtectionScope.CurrentUser);
    }
}

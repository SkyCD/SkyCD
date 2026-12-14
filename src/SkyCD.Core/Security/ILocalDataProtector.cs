namespace SkyCD.Core.Security;

/// <summary>Host-provided OS-backed encryption. Implementations must never store a plaintext encryption key.</summary>
public interface ILocalDataProtector
{
    byte[] Protect(byte[] plaintext, byte[] purpose);
    byte[] Unprotect(byte[] ciphertext, byte[] purpose);
}

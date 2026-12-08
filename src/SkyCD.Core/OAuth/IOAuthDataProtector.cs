using SkyCD.SDK.Services;

namespace SkyCD.Core.OAuth;

/// <summary>Host-provided OS-backed encryption. Implementations must never store a plaintext encryption key.</summary>
public interface IOAuthDataProtector : ILocalDataProtector
{
}

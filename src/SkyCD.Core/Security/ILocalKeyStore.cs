namespace SkyCD.Core.Security;

/// <summary>OS-backed storage of encryption keys. Returned buffers belong to the caller.</summary>
internal interface ILocalKeyStore
{
    byte[]? Read(string keyId);
    void Create(string keyId, byte[] key);
}

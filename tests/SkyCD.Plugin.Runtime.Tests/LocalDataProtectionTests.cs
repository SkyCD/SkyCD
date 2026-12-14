using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using SkyCD.Core.Security;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class LocalDataProtectionTests
{
    [Fact]
    public void PlatformSelection_PreservesDpapiAndFailsClosedOnUnsupportedPlatforms()
    {
        Assert.IsType<WindowsLocalDataProtector>(LocalDataProtectorFactory.Create(OSPlatform.Windows));
        Assert.IsType<KeyringLocalDataProtector>(LocalDataProtectorFactory.Create(OSPlatform.OSX));
        Assert.IsType<KeyringLocalDataProtector>(LocalDataProtectorFactory.Create(OSPlatform.Linux));
        AssertUnavailable(() => LocalDataProtectorFactory.Create(OSPlatform.FreeBSD));
    }

    [Fact]
    public void ReadsExistingCatalogPasswordCiphertext()
    {
        // Original version 1 layout with a fixed key and nonce.
        var keys = new KeyStore();
        keys.Keys["DB5B877FCD3CC75A78851CA3FE91CF80F0FA62A623CF543D52555420AB954689"] =
            Convert.FromHexString("000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F");
        var ciphertext = Convert.FromHexString("01000102030405060708090A0B26AC5EDE51FA12EBAC842DEE0DB9E4D32463A27AA98AA536FD20E4F8C6860A09");
        var protector = new KeyringLocalDataProtector(keys);

        Assert.Equal("catalog-password", Encoding.UTF8.GetString(
            protector.Unprotect(ciphertext, "SkyCD.CatalogProtection.DefaultPassword"u8.ToArray())));
    }

    [Fact]
    public void Encryption_AuthenticatesPurposeVersionNonceCiphertextAndTag()
    {
        var keys = new KeyStore();
        var protector = new KeyringLocalDataProtector(keys);
        byte[] purpose = [1];
        var encrypted = protector.Protect([11, 22, 33], purpose);
        Assert.NotEqual(encrypted, protector.Protect([11, 22, 33], purpose));
        foreach (var offset in new[] { 0, 1, 13, 29 })
        {
            var changed = encrypted.ToArray();
            changed[offset] ^= 1;
            AssertUnavailable(() => protector.Unprotect(changed, purpose));
        }
        // Even the same key cannot decrypt data moved to a different namespace.
        keys.Keys[Convert.ToHexString(SHA256.HashData(new byte[] { 2 }))] = keys.Keys.Values.Single().ToArray();
        AssertUnavailable(() => protector.Unprotect(encrypted, [2]));
        AssertUnavailable(() => protector.Unprotect([], purpose));
    }

    [Theory]
    [InlineData("read")]
    [InlineData("create")]
    [InlineData("not-persisted")]
    [InlineData("invalid-key")]
    public void KeyringFailure_DoesNotLeakNativeErrors(string failure)
    {
        var protector = new KeyringLocalDataProtector(new KeyStore { Failure = failure });
        var error = Assert.Throws<SecureStorageUnavailableException>(() => protector.Protect([1], [2]));
        Assert.DoesNotContain("sensitive", error.ToString());
        Assert.Null(error.InnerException);
    }

    [Fact]
    public void MissingKey_DoesNotCreateReplacement()
    {
        var keys = new KeyStore();
        var protector = new KeyringLocalDataProtector(keys);
        var encrypted = protector.Protect([1], [2]);
        Assert.Equal(new byte[] { 1 }, protector.Unprotect(encrypted, [2]));
        Assert.All(keys.ReturnedBuffers, buffer => Assert.All(buffer, value => Assert.Equal(0, value)));
        keys.Keys.Clear();
        AssertUnavailable(() => protector.Unprotect(encrypted, [2]));
        Assert.Empty(keys.Keys);
    }

    [NativeKeyringFact]
    public void NativeKeyring_PersistenceAndTamperDetection()
    {
        var purpose = Encoding.UTF8.GetBytes("SkyCD.CatalogProtection.Test." + Guid.NewGuid().ToString("N"));
        var keyId = Convert.ToHexString(SHA256.HashData(purpose));
        try
        {
            var encrypted = LocalDataProtectorFactory.Create().Protect([1, 2, 3], purpose);
            var reopened = LocalDataProtectorFactory.Create();
            Assert.Equal(new byte[] { 1, 2, 3 }, reopened.Unprotect(encrypted, purpose));
            encrypted[^1] ^= 1;
            AssertUnavailable(() => reopened.Unprotect(encrypted, purpose));
        }
        finally
        {
            if (OperatingSystem.IsMacOS()) new MacOSLocalKeyStore().Delete(keyId);
            if (OperatingSystem.IsLinux()) new LinuxLocalKeyStore().Delete(keyId);
        }
    }

    [UnavailableKeyringFact]
    public void NativeKeyring_Unavailable_FailsClosed()
    {
        var protector = LocalDataProtectorFactory.Create();
        AssertUnavailable(() => protector.Protect([1], Encoding.UTF8.GetBytes(Guid.NewGuid().ToString())));
    }

    private static void AssertUnavailable(Action action) => Assert.Throws<SecureStorageUnavailableException>(action);

    private sealed class KeyStore : ILocalKeyStore
    {
        public Dictionary<string, byte[]> Keys { get; } = new();
        public List<byte[]> ReturnedBuffers { get; } = [];
        public string? Failure { get; set; }
        public byte[]? Read(string keyId)
        {
            if (Failure == "read") throw new IOException("sensitive native error");
            if (!Keys.TryGetValue(keyId, out var value)) return null;
            var result = Failure == "invalid-key" ? new byte[1] : value.ToArray();
            ReturnedBuffers.Add(result);
            return result;
        }
        public void Create(string keyId, byte[] key)
        {
            if (Failure == "create") throw new IOException("sensitive native error");
            if (Failure != "not-persisted") Keys.Add(keyId, key.ToArray());
        }
    }
}

internal sealed class NativeKeyringFactAttribute : FactAttribute
{
    public NativeKeyringFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("SKYCD_TEST_NATIVE_SECURE_STORAGE") != "1")
            Skip = "Requires an isolated, unlocked OS keyring; enabled in native secure storage CI.";
    }
}

internal sealed class UnavailableKeyringFactAttribute : FactAttribute
{
    public UnavailableKeyringFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("SKYCD_TEST_UNAVAILABLE_SECURE_STORAGE") != "1")
            Skip = "Requires a deliberately unavailable/locked OS keyring; enabled in native secure storage CI.";
    }
}

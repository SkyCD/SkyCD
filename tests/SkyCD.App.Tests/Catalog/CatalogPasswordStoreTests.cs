using System;
using System.Threading.Tasks;
using SecureStore;
using SkyCD.App;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CatalogPasswordStoreTests
{
    [NativeKeyringFact]
    public async Task NativeKeyring_PersistsAndClearsCatalogPassword()
    {
        var serviceName = $"org.skycd.tests.{Guid.NewGuid():N}";
        var writer = CatalogPasswordStore.Open(serviceName);
        try
        {
            await writer.SetAsync(CatalogPasswordStore.Key, "integration-test-password");
            var reader = CatalogPasswordStore.Open(serviceName);
            Assert.Equal("integration-test-password", await reader.GetAsync(CatalogPasswordStore.Key));
            await reader.DeleteAsync(CatalogPasswordStore.Key);
            Assert.Null(await writer.GetAsync(CatalogPasswordStore.Key));
        }
        finally
        {
            await writer.DeleteAsync(CatalogPasswordStore.Key);
        }
    }

    [UnavailableKeyringFact]
    public async Task NativeKeyring_Unavailable_FailsClosed()
    {
        var serviceName = $"org.skycd.tests.{Guid.NewGuid():N}";
        await Assert.ThrowsAsync<SecureStoreException>(async () =>
            await CatalogPasswordStore.Open(serviceName).SetAsync(CatalogPasswordStore.Key, "integration-test-password"));
    }
}

internal sealed class NativeKeyringFactAttribute : FactAttribute
{
    public NativeKeyringFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("SKYCD_TEST_NATIVE_SECURE_STORAGE") != "1")
            Skip = "Requires an isolated, unlocked OS credential store.";
    }
}

internal sealed class UnavailableKeyringFactAttribute : FactAttribute
{
    public UnavailableKeyringFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("SKYCD_TEST_UNAVAILABLE_SECURE_STORAGE") != "1")
            Skip = "Requires a deliberately unavailable OS credential store.";
    }
}

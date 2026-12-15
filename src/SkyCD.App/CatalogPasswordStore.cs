using SecureStore;

namespace SkyCD.App;

internal static class CatalogPasswordStore
{
    internal const string Key = "default-catalog-password";

    internal static ICredentialStore Open(string serviceName = "org.skycd.SkyCD") =>
        CredentialStoreFactory.Create(new SecureStoreOptions
        {
            ServiceName = serviceName,
            Label = "SkyCD"
        });
}

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using SkyCD.Core.OAuth;
using SkyCD.Documents;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Accounts;
using SkyCD.Presentation.Scanning;

namespace SkyCD.App.InternetSources;

internal static class MagixCatalogMigration
{
    private const string SessionProperty = "skycd.magix_session";

    internal static bool HasLegacyConnection(CatalogDocument? folder) =>
        folder is not null && InternetSourceRefreshSettings.IsAccount(folder) &&
        Equals(folder.Properties.GetValueOrDefault(CatalogAccountReader.ProviderKey), "magix") &&
        InternetSourceRefreshSettings.ReadEncryptedConnection(folder.Properties) is string { Length: > 0 } connection &&
        !CatalogPropertyProtection.IsEncrypted(connection);

    internal static string? ReadConnection(string accountId, string ciphertext)
    {
        if (CatalogPropertyProtection.CatalogPassword is null)
        {
            return null;
        }

        if (CatalogPropertyProtection.IsEncrypted(ciphertext))
        {
            var decoded = CatalogPropertyProtection.Read(SessionProperty, ciphertext);
            return ReferenceEquals(decoded, ciphertext) ? null : decoded as string;
        }

        var plaintext = OAuthDataProtectorFactory.Create().Unprotect(Convert.FromBase64String(ciphertext),
            Encoding.UTF8.GetBytes($"SkyCD.Magix.Folder:{accountId}"));
        try
        {
            return Encoding.UTF8.GetString(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    // The first shared scan matches the previous account-owned entries by their existing record IDs.
    // Once the root is a network folder, its entries are matched through the normal source ownership.
    internal static void MatchLegacyEntries(CatalogDocument existing, IReadOnlyList<CatalogDocument> incoming)
    {
        if (!InternetSourceRefreshSettings.IsAccount(existing))
        {
            return;
        }

        foreach (var document in incoming)
        {
            document.Properties[CatalogAccountReader.ProviderKey] = existing.Properties[CatalogAccountReader.ProviderKey];
            document.Properties[CatalogAccountReader.KeyKey] = existing.Properties[CatalogAccountReader.KeyKey];
        }
    }
}

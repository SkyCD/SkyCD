using System.Collections.Generic;
using SkyCD.Documents;
using SkyCD.Presentation.Accounts;
using SkyCD.Presentation.Scanning;

namespace SkyCD.App.InternetSources;

internal static class MagixCatalogMigration
{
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

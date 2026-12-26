using System;
using System.Collections.Generic;
using SkyCD.Core.Catalog.Scope;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Plugin.Runtime.Security;
using SdkProperties = SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection;

namespace SkyCD.Presentation.Catalog;

internal static class CatalogPropertySave
{
    internal static PropertiesCollection Merge(PropertiesCollection existing, SdkProperties incoming,
        Func<IReadOnlySet<string>>? resolveSecretNames)
    {
        var secretNames = resolveSecretNames?.Invoke();
        var replacement = new PropertiesCollection();
        foreach (var (key, stored) in existing)
        {
            if (IsHostOwned(key) || secretNames?.Contains(key) == true)
            {
                replacement[key] = stored;
            }
            else if (CatalogPropertyModelRegistry.IsRegisteredCatalogProperty(key))
            {
                if (incoming.TryGetValue(key, out var value))
                {
                    replacement[key] = value;
                }
            }
            else
            {
                replacement[key] = stored;
            }
        }

        foreach (var (key, value) in incoming)
        {
            if (replacement.ContainsKey(key) || IsHostOwned(key) || secretNames?.Contains(key) == true ||
                CatalogPropertyProtection.IsEncrypted(value))
            {
                continue;
            }

            replacement[key] = value;
        }

        return replacement;
    }

    private static bool IsHostOwned(string key) =>
        InternetSourceRefreshSettings.IsCredentialStorageProperty(key);
}

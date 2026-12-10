using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Localization;

namespace SkyCD.UI.Localization;

/// <summary>Collects embedded catalogs before publishing them to a host namespace.</summary>
public static class TranslationCatalogRegistration
{
    public static bool Register(
        ILocalizationService localizer, string namespaceName, params IEnumerable<ITranslationRegistryConsumer> consumers)
    {
        var registry = new ScopedRegistry();
        foreach (var consumer in consumers)
        {
            consumer.InitializeTranslationRegistry(registry);
        }

        var catalogs = registry.Catalogs.ToArray();
        if (catalogs.Length == 0)
        {
            return false;
        }

        localizer.Register(namespaceName, culture =>
        {
            var documents = catalogs.Select(catalog => catalog.GetCatalog(culture)).OfType<string>().ToArray();
            return documents.Length == 0 ? null : string.Join("\n", documents);
        });
        return true;
    }

    private sealed class ScopedRegistry : ITranslationRegistry
    {
        public List<EmbeddedTranslationCatalog> Catalogs { get; } = [];

        public void RegisterCatalog(EmbeddedTranslationCatalog catalog)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            Catalogs.Add(catalog);
        }
    }
}

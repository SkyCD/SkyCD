using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Localization;

namespace SkyCD.UI.Localization;

/// <summary>Publishes a plugin's embedded catalogs to a host namespace.</summary>
public static class TranslationCatalogRegistration
{
    public static void Register(
        ILocalizationService localizer, string namespaceName, IReadOnlyList<EmbeddedTranslationCatalog> catalogs)
    {
        var registered = catalogs.ToArray();
        localizer.Register(namespaceName, culture =>
        {
            var documents = registered.Select(catalog => catalog.GetCatalog(culture)).OfType<string>().ToArray();
            return documents.Length == 0 ? null : string.Join("\n", documents);
        });
    }
}

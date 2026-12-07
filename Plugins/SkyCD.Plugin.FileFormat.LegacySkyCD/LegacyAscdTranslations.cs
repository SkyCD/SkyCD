using System.Collections.Generic;
using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.FileFormat.LegacySkyCD;

public sealed class LegacyAscdTranslations : ILocalizationPluginCapability
{
    private static readonly EmbeddedTranslationCatalog Catalogs =
        new(typeof(LegacyAscdTranslations).Assembly, "SkyCD.Plugin.FileFormat.LegacySkyCD.Translations.");

    public IReadOnlyDictionary<string, string> GetTranslations() => Catalogs.GetTranslations();

    public IEnumerable<string> GetSupportedCultures() => Catalogs.GetSupportedCultures();

    public string? GetCatalog(string cultureName) => Catalogs.GetCatalog(cultureName);
}

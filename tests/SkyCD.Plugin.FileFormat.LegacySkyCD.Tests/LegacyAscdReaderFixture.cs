using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.TestFixtures;

internal static class LegacyAscdReaderFixture
{
    private static readonly ITranslationProvider Translations = CreateTranslations();

    internal static LegacyAscdPlugin CreateReader() => new(Translations);

    private static ITranslationProvider CreateTranslations()
    {
        var localizer = new LocalizationService();
        var namespaceName = TranslationNamespace.FromAssemblyName(
            typeof(LegacyAscdPlugin).Assembly.GetName().Name, "SkyCD.Plugin.Legacy.Scd");
        localizer.Register(namespaceName, new LegacyAscdTranslations());
        return new ScopedTranslationProvider(localizer.ForNamespace(namespaceName));
    }
}

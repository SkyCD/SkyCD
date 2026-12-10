using SkyCD.Plugin.FileFormat.NativeSkyCD;
using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.TestFixtures;

internal static class LegacyAscdReaderFixture
{
    private static readonly ITranslationProvider Translations = CreateTranslations();

    internal static NativeAscdPlugin CreateReader() => new(Translations);

    private static ITranslationProvider CreateTranslations()
    {
        var localizer = new LocalizationService();
        var namespaceName = TranslationNamespace.FromAssemblyName(
            typeof(NativeAscdPlugin).Assembly.GetName().Name, "SkyCD.Plugin.FileFormat.NativeSkyCD");
        TranslationCatalogRegistration.Register(localizer, namespaceName, [
            new EmbeddedTranslationCatalog(typeof(NativeAscdPlugin).Assembly,
                "SkyCD.Plugin.FileFormat.NativeSkyCD.Translations.")
        ]);
        return new ScopedTranslationProvider(localizer.ForNamespace(namespaceName));
    }
}

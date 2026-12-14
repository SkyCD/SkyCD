#if NATIVE_ASCD_CONFORMANCE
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
        var registry = new FixtureRegistry();
        _ = new NativeAscdTranslations(registry);
        TranslationCatalogRegistration.Register(localizer, namespaceName, [registry.Catalog!]);
        return new ScopedTranslationProvider(localizer.ForNamespace(namespaceName));
    }

    private sealed class FixtureRegistry : ITranslationRegistry
    {
        public EmbeddedTranslationCatalog? Catalog { get; private set; }

        public void RegisterCatalog(EmbeddedTranslationCatalog catalog) => Catalog = catalog;
    }
}
#else
using SkyCD.Plugin.Sample.CatalogFixture;

namespace SkyCD.TestFixtures;

internal static class LegacyAscdReaderFixture
{
    internal static AscdCatalogFixture CreateReader() => new();
}
#endif

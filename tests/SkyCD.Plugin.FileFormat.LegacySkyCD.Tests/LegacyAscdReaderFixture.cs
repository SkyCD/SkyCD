#if NATIVE_ASCD_CONFORMANCE
using SkyCD.Core.Localization;
using SkyCD.Plugin.FileFormat.NativeSkyCD;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Services;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;

namespace SkyCD.TestFixtures;

internal static class LegacyAscdReaderFixture
{
    private static readonly ITranslationService Translations = CreateTranslations();

    internal static NativeAscdPlugin CreateReader() => new(Translations);

    private static ITranslationService CreateTranslations()
    {
        var localizer = new LocalizationService();
        var namespaceName = TranslationNamespace.FromAssemblyName(
            typeof(NativeAscdPlugin).Assembly.GetName().Name, "SkyCD.Plugin.FileFormat.NativeSkyCD");
        var registry = new TestTranslationRegistry();
        _ = new NativeAscdTranslations(registry);
        TranslationCatalogRegistration.Register(localizer, namespaceName, registry.Catalogs);
        var scope = localizer.ForNamespace(namespaceName);
        return new TestTranslationRegistry(key => scope.Get(key), (key, args) => scope.Format(key, args));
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

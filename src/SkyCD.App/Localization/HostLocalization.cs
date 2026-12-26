using DryIoc;
using SkyCD.Core.DependencyInjection;
using SkyCD.Core.Localization;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.App.Localization;

internal static class HostLocalization
{
    internal static ILocalizationService Register()
    {
        ServiceProvider.RegisterHostServices(RegisterServices);
        return ServiceProvider.ResolveHost<ILocalizationService>();
    }

    private static void RegisterServices(IRegistrator registrator)
    {
        registrator.RegisterDelegate<ILocalizationService>(static _ =>
        {
            var localizer = LocalizationService.Current;
            RegisterControlCatalog(localizer);
            CoreTranslations.Register(localizer);
            localizer.RegisterEmbeddedCoreCatalog(typeof(AppUiKeys).Assembly, "SkyCD.Presentation.Translations.");

            return localizer;
        }, Reuse.Singleton);
    }

    internal static void RegisterControlCatalog(LocalizationService localizer) =>
        localizer.RegisterEmbeddedCoreCatalog(typeof(HostLocalization).Assembly, "SkyCD.App.Translations.");
}

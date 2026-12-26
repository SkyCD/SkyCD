using SkyCD.Core.DependencyInjection;
using SkyCD.Core.Localization;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.App.Localization;

internal static class HostLocalization
{
    internal static ILocalizationService Register(string? userLanguageDirectory)
    {
        ServiceProvider.RegisterHostSingleton<ILocalizationService>(() =>
        {
            var localizer = LocalizationService.Current;
            RegisterControlCatalog(localizer);
            CoreTranslations.Register(localizer);
            localizer.RegisterEmbeddedCoreCatalog(typeof(AppUiKeys).Assembly, "SkyCD.Presentation.Translations.");
            if (userLanguageDirectory is { Length: > 0 })
            {
                localizer.AddLanguagePacks(userLanguageDirectory);
            }

            return localizer;
        });

        return ServiceProvider.ResolveHost<ILocalizationService>();
    }

    internal static void RegisterControlCatalog(LocalizationService localizer) =>
        localizer.RegisterEmbeddedCoreCatalog(typeof(HostLocalization).Assembly, "SkyCD.App.Translations.");
}

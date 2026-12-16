using SkyCD.UI.Localization;

namespace SkyCD.App.Localization;

public static class AppControlTranslations
{
    public static void Register(LocalizationService localizer) =>
        localizer.RegisterEmbeddedCoreCatalog(typeof(AppControlTranslations).Assembly, "SkyCD.App.Translations.");
}

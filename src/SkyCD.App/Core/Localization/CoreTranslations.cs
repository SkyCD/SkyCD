using SkyCD.UI.Localization;

namespace SkyCD.Core.Localization;

public static class CoreTranslations
{
    public static void Register(LocalizationService localizer) =>
        localizer.RegisterEmbeddedCoreCatalog(typeof(CoreTranslations).Assembly, "SkyCD.Core.Translations.");
}

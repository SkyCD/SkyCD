using SkyCD.Core.Localization;
using System.Runtime.CompilerServices;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Components.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Tests;

internal static class HostTranslationSetup
{
    [ModuleInitializer]
    internal static void RegisterCatalogs()
    {
        var localizer = LocalizationService.Current;
        ComponentTranslations.Register(localizer);
        CoreTranslations.Register(localizer);
        localizer.RegisterEmbeddedCoreCatalog(typeof(AppUiKeys).Assembly, "SkyCD.Presentation.Translations.");
    }
}

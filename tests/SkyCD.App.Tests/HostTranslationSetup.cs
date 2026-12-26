using System.Runtime.CompilerServices;
using SkyCD.App.DependencyInjection;
using SkyCD.UI.Localization;

namespace SkyCD.Tests;

internal static class HostTranslationSetup
{
    [ModuleInitializer]
    internal static void RegisterCatalogs() => AppContainer.CreateContainer();

    internal static void RegisterControlCatalog(LocalizationService localizer) =>
        localizer.RegisterEmbeddedCoreCatalog(typeof(AppContainer).Assembly, "SkyCD.App.Translations.");
}

using SkyCD.App.Localization;
using SkyCD.Core.Localization;
using System;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml.Styling;
using SkyCD.UI.Styles;
using SkyCD.App.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.Presentation.ViewModels;

[assembly: AvaloniaTestApplication(typeof(SkyCD.UI.Tests.TestAppBuilder))]

namespace SkyCD.UI.Tests;

public static class TestAppBuilder
{
    static TestAppBuilder()
    {
        AppControlTranslations.Register(LocalizationService.Current);
        CoreTranslations.Register(LocalizationService.Current);
        LocalizationService.Current.RegisterEmbeddedCoreCatalog(
            typeof(AppUiKeys).Assembly, "SkyCD.Presentation.Translations.");
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<TestApplication>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    // Mirrors src/SkyCD.App/App.axaml so templated controls realize their item containers and
    // DynamicResource lookups see the same SimpleTheme, design tokens and style dictionaries.
    private sealed class TestApplication : Application
    {
        public override void Initialize()
        {
            // The desktop host registers pack keys before any icon picker opens. The headless
            // host has to do the same, or the status picker searches an empty catalog.
            StatusIconCatalog.RegisterKeys(StatusIconResolver.GetAllKeys());

            Styles.Add(new SkyCdTheme());
            foreach (var style in new[] { "ControlLabels", "TreeViewStyles", "MenuStyles" })
            {
                var uri = new Uri($"avares://SkyCD.App/Styles/{style}.axaml");
                Styles.Add(new StyleInclude(uri) { Source = uri });
            }
        }
    }
}

using NuGet.Versioning;
using System.Runtime.CompilerServices;
using SkyCD.App.DependencyInjection;
using SkyCD.UI.Localization;

namespace SkyCD.Cli.Tests;

internal static class CliTranslationSetup
{
    [ModuleInitializer]
    internal static void RegisterHostServices()
    {
        // The catalog-format fixtures declare a stable 3.0.0 minimum.
        ServiceProvider.RegisterInstance(new NuGetVersion(3, 0, 0));
        ServiceProvider.ResolveHost<ILocalizationService>();
    }
}

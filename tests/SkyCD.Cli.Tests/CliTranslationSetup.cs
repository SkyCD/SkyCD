using System.Runtime.CompilerServices;
using SkyCD.Core.DependencyInjection;
using SkyCD.UI.Localization;

namespace SkyCD.Cli.Tests;

internal static class CliTranslationSetup
{
    [ModuleInitializer]
    internal static void RegisterCatalogs() => ServiceProvider.ResolveHost<ILocalizationService>();
}

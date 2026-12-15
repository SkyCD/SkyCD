using System.Runtime.CompilerServices;
using SkyCD.Core.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Cli.Tests;

internal static class CliTranslationSetup
{
    [ModuleInitializer]
    internal static void RegisterCatalogs() => CoreTranslations.Register(LocalizationService.Current);
}

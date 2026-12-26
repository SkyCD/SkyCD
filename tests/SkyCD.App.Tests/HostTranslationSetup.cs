using System.Runtime.CompilerServices;
using SkyCD.App.Localization;

namespace SkyCD.Tests;

internal static class HostTranslationSetup
{
    [ModuleInitializer]
    internal static void RegisterCatalogs() => HostLocalization.Register(userLanguageDirectory: null);
}

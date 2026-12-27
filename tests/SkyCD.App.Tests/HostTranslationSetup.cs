using System.Runtime.CompilerServices;
using SkyCD.App.DependencyInjection;

namespace SkyCD.Tests;

internal static class HostTranslationSetup
{
    [ModuleInitializer]
    internal static void RegisterCatalogs() => AppContainer.CreateContainer();
}

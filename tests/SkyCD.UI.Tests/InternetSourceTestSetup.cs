using System.Runtime.CompilerServices;
using SkyCD.TestSupport;
using SkyCD.Plugin.InternetSource.Ftp;
using SkyCD.Plugin.InternetSource.WebDav;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Presentation.Scanning;

namespace SkyCD.UI.Tests;

internal static class InternetSourceTestSetup
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        var icons = DiscoveredPluginFactory.HeadlessIconResolver;
        RemoteCatalogProviderRegistry.SetEnabledProviders(
            [new FtpInternetSource(icons, new InMemoryPluginSettingsStorage()), new WebDavInternetSource(icons)]);
    }
}

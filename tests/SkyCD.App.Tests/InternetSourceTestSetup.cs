using System.Runtime.CompilerServices;
using SkyCD.Plugin.InternetSource.Ftp;
using SkyCD.Plugin.InternetSource.Smb;
using SkyCD.Plugin.InternetSource.WebDav;
using SkyCD.Presentation.Scanning;

namespace SkyCD.App.Tests;

internal static class InternetSourceTestSetup
{
    [ModuleInitializer]
    internal static void Initialize() =>
        RemoteCatalogProviderRegistry.SetEnabledProviders([new FtpInternetSource(), new SmbInternetSource(), new WebDavInternetSource()]);
}

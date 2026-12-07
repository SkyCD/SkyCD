using System.Runtime.CompilerServices;
using Avalonia.Media;
using SkyCD.TestSupport;
using SkyCD.SDK.Services;
using SkyCD.Plugin.InternetSource.Ftp;
using SkyCD.Plugin.InternetSource.WebDav;
using SkyCD.Presentation.Scanning;

namespace SkyCD.App.Tests;

internal static class InternetSourceTestSetup
{
    private static readonly IPluginIconResolver Icons = new TestIconResolver();

    [ModuleInitializer]
    internal static void Initialize() =>
        RemoteCatalogProviderRegistry.SetEnabledProviders(
        [
            new FtpInternetSource(Icons, new InMemoryPluginSettingsStorage()),
            new SmbTestProvider(),
            new WebDavInternetSource(Icons)
        ]);

    private sealed class TestIconResolver : IPluginIconResolver
    {
        private readonly DrawingImage image = new();

        public object ResolveEmoji(string emoji) => image;

        public object ResolveImage(byte[] encodedImage) => image;
    }

}

using Avalonia.Media;
using System.Linq;
using SkyCD.Plugin.InternetSource.Magix;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.SDK.Services;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class MagixPluginDiscoveryTests
{
    [Fact]
    public void MagixIsDiscoveredAsAnAccountSession()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(MagixAccountSession).Assembly);

        Assert.Equal("SkyCD.Plugin.InternetSource.Magix", plugin.Id);
        Assert.Equal("SkyCD.Plugin.WebBrowser", Assert.Single(plugin.RequiredPluginIds));
        var account = Assert.IsType<MagixAccountSession>(Assert.Single(plugin.Capabilities.OfType<IAccountSession>()));
        Assert.Throws<PluginIconResolutionException>(() => account.Icon);
    }
    [Fact]
    public void DiscoveryInjectsTheDesktopIconResolverIntoTheCapabilityConstructor()
    {
        var resolver = new TestIconResolver();
        var factory = new DiscoveredPluginFactory(() => resolver);
        var plugin = factory.BuildFromAssembly(typeof(MagixAccountSession).Assembly);
        var account = Assert.Single(plugin.Capabilities.OfType<IAccountSession>());

        Assert.Same(resolver.Image, account.Icon);
    }

    [Fact]
    public void AccountConstructorRejectsANullInjectedResolver()
    {
        Assert.Throws<System.ArgumentNullException>(() => new MagixAccountSession(null!));
    }

    private sealed class TestIconResolver : IPluginIconResolver
    {
        public DrawingImage Image { get; } = new();

        public object ResolveEmoji(string emoji) => throw new System.NotSupportedException();

        public object ResolveImage(byte[] encodedImage) => throw new System.NotSupportedException();

        public object ResolvePluginIcon<T>()
        {
            Assert.Equal(typeof(MagixAccountSession), typeof(T));
            return Image;
        }
    }

}

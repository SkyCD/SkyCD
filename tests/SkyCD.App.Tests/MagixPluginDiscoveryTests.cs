using Avalonia.Media;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.App.Connectivity;
using SkyCD.Presentation.ViewModels;
using SkyCD.Plugin.InternetSource.Magix;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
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
        Assert.Throws<System.ArgumentNullException>(() => new MagixAccountSession(null!, new NetworkAvailability(true)));
    }

    [Fact]
    public async Task DiscoveryInjectsConnectivityAndOfflineStateDisablesSignIn()
    {
        var network = new NetworkAvailability(false);
        var resolver = new TestIconResolver();
        var factory = new DiscoveredPluginFactory(() => resolver, networkAvailability: network);
        var plugin = factory.BuildFromAssembly(typeof(MagixAccountSession).Assembly);
        var session = Assert.IsType<MagixAccountSession>(Assert.Single(plugin.Capabilities.OfType<IAccountSession>()));

        var result = await session.ConnectAsync();
        Assert.False(result.Success);
        Assert.Contains("offline", result.Error);
        await Assert.ThrowsAsync<MagixOfflineException>(() => session.SyncAsync());
        await Assert.ThrowsAsync<MagixOfflineException>(() => session.RefreshFolderAsync("account", "unused", default));

        var connector = new AccountConnectorItemViewModel(session) { IsNetworkOnline = network.IsOnline, AllowSignOut = false };
        await connector.RefreshAsync();
        Assert.True(connector.ShowOfflineSignInHint);
        Assert.False(connector.ConnectCommand.CanExecute(null));

        network.SetOnline(true);
        connector.IsNetworkOnline = network.IsOnline;
        Assert.False(connector.ShowOfflineSignInHint);
        Assert.True(connector.ConnectCommand.CanExecute(null));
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

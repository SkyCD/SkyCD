using System.Linq;
using SkyCD.Plugin.InternetSource.Magix;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.Accounts;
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
        Assert.IsType<MagixAccountSession>(Assert.Single(plugin.Capabilities.OfType<IAccountSession>()));
    }
}

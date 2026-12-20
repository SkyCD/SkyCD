using SkyCD.TestSupport;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using SkyCD.Plugin.Host.SettingsFixture;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Services;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsConfigurationNavigationTests
{
    [AvaloniaFact]
    public async Task MenuCommand_OpensTheContributedConfigurationPage()
    {
        using var cancellation = new CancellationTokenSource();
        var service = new ConfigurationNavigation();
        var factory = new DiscoveredPluginFactory(resolveUserInterfaceService: pluginId =>
        {
            Assert.Equal(FixtureConfigurationCapability.Id, pluginId);
            return service;
        });
        var plugin = factory.BuildFromAssembly(typeof(FixtureConfigurationCapability).Assembly);
        var menu = Assert.Single(plugin.Capabilities.OfType<IMenuPluginCapability>());
        var capability = Assert.IsAssignableFrom<IPluginConfigurationCapability>(menu);
        var page = Assert.Single(capability.Configurations);

        await menu.ExecuteMenuCommandAsync(FixtureConfigurationCapability.CommandId, new MenuCommandContext(), cancellation.Token);

        Assert.Equal(page.ConfigurationId, service.PageId);
        Assert.Equal(cancellation.Token, service.CancellationToken);
    }

    private sealed class ConfigurationNavigation : TestUserInterfaceService
    {
        public string? PageId { get; private set; }
        public CancellationToken CancellationToken { get; private set; }

        public override Task OpenOptionsPageAsync(string pageId, CancellationToken cancellationToken = default)
        {
            PageId = pageId;
            CancellationToken = cancellationToken;
            return Task.CompletedTask;
        }
    }
}

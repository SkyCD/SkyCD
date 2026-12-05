using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Plugin.Runtime.Discovery;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public sealed class MenuCapabilityRegistrationTests
{
    [Fact]
    public void PluginCapabilityServiceRegistrator_RegistersMenuCapability()
    {
        using var container = new DryIoc.Container();
        new CommonRuntimeServiceRegistrator().RegisterServices(container);

        var plugin = new DiscoveredPlugin
        {
            Id = "fixture.menu",
            Name = "Fixture Menu",
            Version = new Version(1, 0, 0),
            MinHostVersion = new Version(3, 0, 0),
            FileName = "fixture.menu.dll",
            Capabilities = [new FixtureMenu()]
        };

        plugin.RegisterPluginServices(container);

        var menuCapabilities = container.Resolve<IEnumerable<IMenuPluginCapability>>().ToList();

        Assert.Contains(menuCapabilities, c => c is FixtureMenu);
    }

    [Fact]
    public void MenuExtensionManager_ResolvesContributionsFromContainer()
    {
        using var container = new DryIoc.Container();
        new CommonRuntimeServiceRegistrator().RegisterServices(container);

        var plugin = new DiscoveredPlugin
        {
            Id = "fixture.menu",
            Name = "Fixture Menu",
            Version = new Version(1, 0, 0),
            MinHostVersion = new Version(3, 0, 0),
            FileName = "fixture.menu.dll",
            Capabilities = [new FixtureMenu()]
        };

        plugin.RegisterPluginServices(container);

        container.Register<MenuExtensionManager>(Reuse.Singleton);
        var manager = container.Resolve<MenuExtensionManager>();

        var toolsContributions = manager.GetMenuContributions("Tools");
        var contribution = Assert.Single(toolsContributions);

        Assert.Equal("fixture.menu.open", contribution.CommandId);
        Assert.Equal("Open fixture", contribution.Title);
        Assert.Equal("Tools", contribution.Location);
    }

    [Fact]
    public async Task MenuExtensionManager_ExecuteAsync_UnknownCommand_ReturnsFailure()
    {
        using var container = new DryIoc.Container();
        new CommonRuntimeServiceRegistrator().RegisterServices(container);

        var plugin = new DiscoveredPlugin
        {
            Id = "fixture.menu",
            Name = "Fixture Menu",
            Version = new Version(1, 0, 0),
            MinHostVersion = new Version(3, 0, 0),
            FileName = "fixture.menu.dll",
            Capabilities = [new FixtureMenu()]
        };

        plugin.RegisterPluginServices(container);

        container.Register<MenuExtensionManager>(Reuse.Singleton);
        var manager = container.Resolve<MenuExtensionManager>();

        var result = await manager.ExecuteAsync(
            "unknown.command",
            new MenuCommandContext(),
            TimeSpan.FromSeconds(1));

        Assert.False(result.Success);
    }

    private sealed class FixtureMenu : IMenuPluginCapability
    {
        public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
            [new("fixture.menu.open", "Open fixture", "Tools")];

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            System.Threading.CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}

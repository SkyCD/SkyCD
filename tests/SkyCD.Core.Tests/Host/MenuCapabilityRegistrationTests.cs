using NuGet.Versioning;
using SkyCD.TestSupport;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.App.DependencyInjection.Registrators;
using SkyCD.SDK.UI.Menu;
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
            MinHostVersion = new NuGetVersion(3, 0, 0),
            FileName = "fixture.menu.dll",
            Capabilities = [new FixtureMenu()]
        };

        PluginServiceRegistrator.RegisterCapabilities(container, plugin);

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
            MinHostVersion = new NuGetVersion(3, 0, 0),
            FileName = "fixture.menu.dll",
            Capabilities = [new FixtureMenu()]
        };

        PluginServiceRegistrator.RegisterCapabilities(container, plugin);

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
            MinHostVersion = new NuGetVersion(3, 0, 0),
            FileName = "fixture.menu.dll",
            Capabilities = [new FixtureMenu()]
        };

        PluginServiceRegistrator.RegisterCapabilities(container, plugin);

        container.Register<MenuExtensionManager>(Reuse.Singleton);
        var manager = container.Resolve<MenuExtensionManager>();

        var result = await manager.ExecuteAsync(
            "unknown.command",
            new TestMenuCatalog(), [],
            TimeSpan.FromSeconds(1));

        Assert.False(result.Success);
    }

    private sealed class FixtureMenu : IMenuPluginCapability
    {
        public IReadOnlyCollection<IPositionedMenuItem> MenuContributions =>
            [new TestMenuItem("fixture.menu.open", "Open fixture", "Tools")];

    }
}

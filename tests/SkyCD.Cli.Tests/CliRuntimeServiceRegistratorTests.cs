using SkyCD.Runtime.PluginMarketplace.Installation;
using System.Collections.Generic;
using DryIoc;
using SkyCD.App.DependencyInjection.Registrators;
using SkyCD.Core.Plugins.Installation;
using SkyCD.Plugin.Runtime.Discovery;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class CliRuntimeServiceRegistratorTests
{
    [Fact]
    public void RegisterServices_RegistersSingletonRegistryAndEmptyPluginSets()
    {
        var container = new Container();
        new CliRuntimeServiceRegistrator().RegisterServices(container);

        Assert.True(container.IsRegistered<ConfiguredPluginInstaller>());
        var first = container.Resolve<CliContributionRegistry>();
        Assert.Same(first, container.Resolve<CliContributionRegistry>());
        Assert.Empty(container.Resolve<IReadOnlyCollection<DiscoveredPlugin>>());
        Assert.Empty(container.Resolve<IReadOnlyDictionary<string, DiscoveredPlugin>>());
    }
}

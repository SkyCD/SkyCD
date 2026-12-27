using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using SkyCD.App.DependencyInjection;
using SkyCD.App.DependencyInjection.Scopes;
using SkyCD.Plugin.Runtime.Discovery;
using Xunit;

namespace SkyCD.Core.Tests;

public sealed class ServiceProviderTests
{
    [Fact]
    public void Resolve_RegistersCommonAndHostServices()
    {
        var loggerFactory = ServiceProvider.Resolve(typeof(ILoggerFactory));

        Assert.IsAssignableFrom<ILoggerFactory>(loggerFactory);
    }

    [Fact]
    public void ReregisterPluginsService_RegistersPluginMetadata()
    {
        PluginRuntimeScope.Refresh();
        var list = ServiceProvider.Resolve(typeof(IReadOnlyCollection<DiscoveredPlugin>));
        var byId = ServiceProvider.Resolve(typeof(IReadOnlyDictionary<string, DiscoveredPlugin>));

        var plugins = Assert.IsAssignableFrom<IReadOnlyCollection<DiscoveredPlugin>>(list);
        var index = Assert.IsAssignableFrom<IReadOnlyDictionary<string, DiscoveredPlugin>>(byId);

        Assert.True(PluginRuntimeScope.HasRegisteredPlugins);

        // The index holds exactly the listed plugins that have a usable id.
        static string[] Ordered(IEnumerable<string> ids) =>
            ids.OrderBy(static id => id, StringComparer.OrdinalIgnoreCase).ToArray();
        var expectedIds = Ordered(plugins
            .Where(static plugin => plugin is not null && !string.IsNullOrWhiteSpace(plugin.Id))
            .Select(static plugin => plugin.Id));
        Assert.Equal(expectedIds, Ordered(index.Keys));
    }

    [Fact]
    public void Resolve_ReturnsMediaExtensionManager()
    {
        PluginRuntimeScope.Refresh();
        var manager = ServiceProvider.Resolve<SkyCD.Plugin.Host.Media.MediaExtensionManager>();

        Assert.NotNull(manager);
        Assert.Equal(long.MaxValue, manager.GetWholeFileReadLimits(long.MaxValue).SourceBytes);
    }
}

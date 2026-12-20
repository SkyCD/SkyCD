using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Provisioning;

namespace SkyCD.Plugin.Runtime.Discovery;

internal sealed class DependencyPluginServiceContainer : IPluginServiceContainer
{
    private volatile DiscoveredPlugin[] providers = [];

    internal void BindProviders(string consumerId, IReadOnlyList<string> dependencyIds,
        IReadOnlyList<DiscoveredPlugin> enabledPlugins)
    {
        var enabledById = enabledPlugins.ToDictionary(plugin => plugin.Id, StringComparer.OrdinalIgnoreCase);
        providers = dependencyIds
            .Where(id => !string.Equals(id, consumerId, StringComparison.OrdinalIgnoreCase))
            .Select(id => enabledById.GetValueOrDefault(id))
            .OfType<DiscoveredPlugin>()
            .ToArray();
    }

    public TService? GetService<TService>() where TService : class
    {
        if (typeof(TService) == typeof(IPluginCapability) ||
            !typeof(IPluginCapability).IsAssignableFrom(typeof(TService)))
        {
            return null;
        }

        return providers.SelectMany(provider => provider.Capabilities).OfType<TService>().FirstOrDefault();
    }

    public object? GetService(string key) => providers
        .Select(provider => provider.NamedServices.GetValueOrDefault(key))
        .FirstOrDefault(service => service is not null);
}

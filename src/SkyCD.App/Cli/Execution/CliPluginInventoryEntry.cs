using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Managers;

namespace SkyCD.Cli.Execution;

internal sealed record CliPluginInventoryEntry(DiscoveredPlugin Plugin, bool IsEnabled, bool IsActive)
{
    public static IReadOnlyList<CliPluginInventoryEntry> Capture(
        PluginManager manager, IReadOnlyList<DiscoveredPlugin> activePlugins)
    {
        var activeIds = activePlugins.Select(plugin => plugin.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var descriptors = manager.GetPluginDescriptors()
            .ToDictionary(descriptor => descriptor.Id, StringComparer.OrdinalIgnoreCase);
        return manager.AvailablePlugins.Select(plugin => new CliPluginInventoryEntry(
            plugin,
            !descriptors.TryGetValue(plugin.Id, out var descriptor) || descriptor.IsEnabled,
            activeIds.Contains(plugin.Id))).ToArray();
    }
}

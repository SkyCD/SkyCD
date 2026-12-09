using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Plugin.Runtime.Collections;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Runtime.Discovery;

/// <summary>
/// Resolves declarative plugin replacements declared with <c>SkyCD.Plugin.Replaces</c> assembly metadata.
/// A replaced plugin is suppressed only when an installed replacement serves every online metadata source
/// it provides, so a partial upgrade never drops a working provider.
/// </summary>
internal static class PluginReplacementPolicy
{
    internal const string ReplacesMetadataKey = "SkyCD.Plugin.Replaces";

    /// <summary>Removes superseded plugins from the discovered set and returns the removed plugins.</summary>
    internal static IReadOnlyList<DiscoveredPlugin> RemoveSuperseded(DiscoveredPluginCollection discovered)
    {
        ArgumentNullException.ThrowIfNull(discovered);

        var replacedIds = discovered
            .SelectMany(static plugin => plugin.ReplacedPluginIds)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (replacedIds.Count == 0)
        {
            return [];
        }

        var superseded = discovered
            .Where(plugin => replacedIds.Contains(plugin.Id) && IsFullyReplaced(plugin, discovered))
            .ToArray();
        foreach (var plugin in superseded)
        {
            discovered.Remove(plugin);
        }

        return superseded;
    }

    /// <summary>
    /// Replaced ids that are not served by an active plugin right now. Their persisted descriptors are hidden
    /// from the plugin list, and reappear when the replacement plugin is uninstalled.
    /// </summary>
    internal static IReadOnlyList<string> HiddenReplacedIds(IReadOnlyList<DiscoveredPlugin> discovered)
    {
        ArgumentNullException.ThrowIfNull(discovered);

        var activeIds = discovered.Select(static plugin => plugin.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return discovered
            .SelectMany(static plugin => plugin.ReplacedPluginIds)
            .Where(id => !activeIds.Contains(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool IsFullyReplaced(DiscoveredPlugin target, IReadOnlyList<DiscoveredPlugin> discovered)
    {
        var providedSources = MetadataSourceIds(target).ToArray();
        if (providedSources.Length == 0)
        {
            return false;
        }

        var replacementSources = discovered
            .Where(plugin => plugin.ReplacedPluginIds.Contains(target.Id, StringComparer.OrdinalIgnoreCase))
            .SelectMany(MetadataSourceIds)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return providedSources.All(replacementSources.Contains);
    }

    private static IEnumerable<string> MetadataSourceIds(DiscoveredPlugin plugin) =>
        plugin.Capabilities.Select(static capability => capability switch
        {
            IMetadataGatherer gatherer when gatherer.Scopes.HasFlag(MetadataGatheringScope.Lookup) => gatherer.SourceId,
            IOnlineMetadataSourceCapability source => source.SourceId,
            _ => null
        }).OfType<string>().Where(static sourceId => !string.IsNullOrWhiteSpace(sourceId));
}

using System.Collections.Generic;
using SkyCD.Plugin.Runtime.Collections;
using SkyCD.Runtime.PluginMarketplace.Loading;
using SkyCD.Plugin.Runtime.Documents;

namespace SkyCD.Plugin.Runtime.Discovery;

/// <summary>
/// A completed discovery walk that has not touched live plugin state yet. Building it is the expensive
/// part and runs off the UI thread; <see cref="SkyCD.Plugin.Runtime.Managers.PluginManager.ApplyDiscovery"/>
/// swaps the plugin set on the caller's thread.
/// </summary>
public sealed record PluginDiscovery(
    DiscoveredPluginCollection Discovered,
    IReadOnlyCollection<PluginLoadContext> LoadedContexts)
{
    public IReadOnlyCollection<PluginDocument> IncompatiblePlugins { get; init; } = [];

    /// <summary>Installed plugins dropped because an installed replacement serves all of their sources.</summary>
    public IReadOnlyCollection<string> SupersededPluginIds { get; init; } = [];
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.Couchbase.Repository;
using SkyCD.Plugin.Runtime.Collections;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Ai;
using SkyCD.SDK.Capabilities.AiText;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Logging;
using SkyCD.SDK.Capabilities.Logging;
using SkyCD.SDK.Capabilities.Provisioning;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Repositories;

namespace SkyCD.Plugin.Runtime.Managers;

/// <summary>
/// Unified plugin manager for discovery, loading, and capability lookup.
/// </summary>
public sealed class PluginManager(
    ILogger<PluginManager> logger,
    AssembliesListFactory assembliesListFactory,
    DiscoveredPluginFactory discoveredPluginFactory,
    IRepository<PluginDocument> pluginRepository,
    ILoggerFactory? loggerFactory = null)
{
    private readonly DiscoveredPluginCollection plugins = [];
    private IReadOnlyCollection<DiscoveredPlugin> availablePlugins = [];
    private volatile DiscoveredPlugin[] aiTextPlugins = [];
    private readonly HashSet<Assembly> bundledAssemblies = [];

    public IReadOnlyCollection<DiscoveredPlugin> Plugins => plugins;

    /// <summary>Compatible discovered plugins, including disabled plugins for Options drafts.</summary>
    public IReadOnlyCollection<DiscoveredPlugin> AvailablePlugins => availablePlugins;

    public event EventHandler? PluginsChanged;

    public void RegisterBundledAssembly(Assembly assembly) => bundledAssemblies.Add(assembly);

    /// <summary>Returns compatible discovered plugins, including disabled plugins, with the requested capability.</summary>
    public IReadOnlyList<string> GetAvailablePluginIds<TCapability>()
        where TCapability : class, IPluginCapability => availablePlugins
        .Where(static plugin => plugin.Capabilities.OfType<TCapability>().Any())
        .Select(static plugin => plugin.Id)
        .ToArray();

    public IReadOnlyList<TCapability> GetCapabilities<TCapability>()
        where TCapability : class, IPluginCapability
    {
        return plugins
            .SelectMany(plugin => plugin.Capabilities)
            .OfType<TCapability>()
            .ToList();
    }

    /// <summary>
    /// Walks the given folders and returns the discovered plugin set without touching live plugin state.
    /// This is the expensive part of discovery; a caller that scans interactively can run it off the UI
    /// thread and then call <see cref="ApplyDiscovery"/> on the UI thread.
    /// </summary>
    public PluginDiscovery BuildDiscovery(
        string? pluginDirectory,
        Version hostVersion,
        CancellationToken cancellationToken = default)
    {
        var normalizedDirectories = (pluginDirectory ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        logger.LogInformation("Discovering plugins for host {HostVersion} across {DirectoryCount} configured directories.",
            hostVersion, normalizedDirectories.Length);
        var incompatible = new List<PluginDocument>();
        var discovered = DiscoverByAssemblyScan(normalizedDirectories, hostVersion, incompatible, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        logger.LogInformation("Plugin discovery found {CompatibleCount} compatible and {IncompatibleCount} incompatible plugins.",
            discovered.Count, incompatible.Count);
        return new PluginDiscovery(discovered, assembliesListFactory.LoadedContexts) { IncompatiblePlugins = incompatible };
    }

    /// <summary>Swaps the live plugin set to a completed <see cref="BuildDiscovery"/> result.</summary>
    public void ApplyDiscovery(PluginDiscovery discovery)
    {
        ArgumentNullException.ThrowIfNull(discovery);

        ActivateDiscovery(discovery, PersistDiscovery(discovery));
    }

    /// <summary>Persists discovery off-thread and activates it on the caller's context.</summary>
    public async Task<IReadOnlyList<PluginDocument>> ApplyDiscoveryAsync(PluginDiscovery discovery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(discovery);

        // Once persistence starts, finish activating the same snapshot to keep the runtime and repository aligned.
        var descriptors = await Task.Run(() => PersistDiscovery(discovery), cancellationToken);
        ActivateDiscovery(discovery, descriptors);
        return descriptors;
    }

    private IReadOnlyList<PluginDocument> PersistDiscovery(PluginDiscovery discovery)
    {
        var descriptorsById = discovery.Discovered.Select(plugin => plugin.ToDocument())
            .Concat(discovery.IncompatiblePlugins)
            .DistinctBy(plugin => plugin.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        PluginRepository.UpsertPluginDocuments(pluginRepository, descriptorsById);
        return GetPluginDescriptors();
    }

    private void ActivateDiscovery(PluginDiscovery discovery, IReadOnlyList<PluginDocument> descriptors)
    {
        // Existing consumers can still be using capabilities from the previous discovery.
        // Let their collectible contexts unload once those consumers release them.
        logger.LogInformation("Applying plugin discovery results for {PluginCount} compatible plugins.",
            discovery.Discovered.Count);
        availablePlugins = discovery.Discovered;
        plugins.Import(discovery.Discovered, descriptors);
        foreach (var plugin in plugins)
        {
            foreach (var consumer in plugin.Capabilities.OfType<IPluginLoggerConsumer>())
            {
                var category = $"SkyCD.Plugins.{plugin.Id}.{consumer.GetType().Name}";
                try
                {
                    consumer.InitializeLogger(new HostPluginLogger(loggerFactory?.CreateLogger(category) ?? logger));
                }
                catch (Exception exception)
                {
                    logger.LogWarning("Plugin {PluginId} logger initialization failed ({ExceptionType}).",
                        plugin.Id, exception.GetType().Name);
                }
            }
        }

        aiTextPlugins = plugins.ToArray();
        var aiText = new PluginAiTextGenerationApi(() => aiTextPlugins, logger);
        var ai = new PluginAiGenerationApi(() => aiTextPlugins, logger);
        foreach (var consumer in availablePlugins.SelectMany(plugin => plugin.Capabilities)
                     .OfType<IAiGenerationConsumer>())
        {
            consumer.InitializeAiGeneration(ai);
        }

        foreach (var consumer in availablePlugins.SelectMany(plugin => plugin.Capabilities)
                     .OfType<IAiTextGenerationConsumer>())
        {
            consumer.InitializeAiTextGeneration(aiText);
        }
        InitializeRequiredPluginCapabilities();
        PluginsChanged?.Invoke(this, EventArgs.Empty);
        logger.LogInformation("Applied plugin discovery results with {EnabledCount} enabled plugins.", aiTextPlugins.Length);
    }

    /// <summary>
    /// Hands each enabled consumer the capabilities of the provider its contract names. The host knows only
    /// the SDK provisioning hook and the provider id, so the NuGet link alone decides the provider.
    /// </summary>
    private void InitializeRequiredPluginCapabilities()
    {
        var enabled = plugins.ToArray();
        foreach (var consumerPlugin in enabled)
        {
            foreach (var consumer in consumerPlugin.Capabilities.OfType<IRequiredPluginCapabilityConsumer>())
            {
                var provider = enabled.FirstOrDefault(plugin =>
                    !string.Equals(plugin.Id, consumerPlugin.Id, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(plugin.Id, consumer.ProviderId, StringComparison.OrdinalIgnoreCase));
                try
                {
                    consumer.InitializeRequiredProvider(
                        provider is null ? null : RequiredPluginCapabilities.CreateProviderView(provider));
                    if (provider is null)
                    {
                        logger.LogWarning(
                            "Plugin {PluginId} requires provider plugin {ProviderId} but it is not enabled.",
                            consumerPlugin.Id, consumer.ProviderId);
                    }
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception,
                        "Plugin {PluginId} did not accept the capabilities of provider plugin {ProviderId}.",
                        consumerPlugin.Id, consumer.ProviderId);
                }
            }
        }
    }

    /// <summary>Rebuilds the plugin set from the given folders in one pass.</summary>
    public void Discover(string? pluginDirectory, Version hostVersion, CancellationToken cancellationToken = default) =>
        ApplyDiscovery(BuildDiscovery(pluginDirectory, hostVersion, cancellationToken));

    public IReadOnlyList<PluginDocument> GetPluginDescriptors()
    {
        return pluginRepository
            .GetAll()
            .Where(static mapped => !string.IsNullOrWhiteSpace(mapped.Id))
            .Select(static mapped =>
            {
                mapped.Constraints ??= new PluginConstraintsDocument();
                return mapped;
            })
            .ToList();
    }

    public void SavePluginEnabledStates(IEnumerable<(string PluginId, bool IsEnabled)> states)
    {
        ArgumentNullException.ThrowIfNull(states);

        var byId = GetPluginDescriptors()
            .ToDictionary(static descriptor => descriptor.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var (pluginId, isEnabled) in states)
        {
            if (string.IsNullOrWhiteSpace(pluginId))
            {
                continue;
            }

            if (byId.TryGetValue(pluginId, out var descriptor))
            {
                descriptor.IsEnabled = isEnabled;
                descriptor.IsEnabledExplicitlySet = true;
                continue;
            }

            byId[pluginId] = new PluginDocument
            {
                Id = pluginId,
                IsEnabled = isEnabled,
                IsEnabledExplicitlySet = true,
                IsAvailable = false
            };
        }

        foreach (var descriptor in byId.Values)
        {
            pluginRepository.Save(descriptor.Id, descriptor);
        }
    }

    private DiscoveredPlugin? DiscoverFromAssembly(
        Assembly assembly, Version hostVersion, ICollection<PluginDocument> incompatible)
    {
        try
        {
            var plugin = discoveredPluginFactory.BuildFromAssembly(assembly);

            if (PluginCompatibilityEvaluator.IsCompatible(plugin.MinHostVersion, plugin.MaxHostVersion, hostVersion))
            {
                return plugin;
            }

            logger.LogWarning(
                "Skipped plugin '{PluginId}' on host version {HostVersion}: required host versions {MinimumHostVersion} to {MaximumHostVersion}.",
                plugin.Id, hostVersion, plugin.MinHostVersion, plugin.MaxHostVersion?.ToString() ?? "unbounded");
            var descriptor = plugin.ToDocument();
            descriptor.IsAvailable = false;
            descriptor.IsHostIncompatible = true;
            incompatible.Add(descriptor);
            return null;
        }
        catch (Exception exception)
        {
            // Plugin binaries are untrusted: a stale assembly can throw binding errors (for example
            // MissingMethodException) while being inspected, and discovery must stay fail-safe.
            logger.LogWarning(exception,
                "Skipped assembly '{AssemblyName}' because it could not be loaded as a compatible plugin.",
                assembly.FullName);
            return null;
        }
    }

    private DiscoveredPluginCollection DiscoverByAssemblyScan(
        IEnumerable<string> directories,
        Version hostVersion,
        ICollection<PluginDocument> incompatible,
        CancellationToken cancellationToken)
    {
        var discovered = new DiscoveredPluginCollection();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var assemblies = assembliesListFactory.BuildFromPaths(directories, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        foreach (var assembly in bundledAssemblies.Concat(assemblies).Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var plugin = DiscoverFromAssembly(assembly, hostVersion, incompatible);
            if (plugin is null)
            {
                continue;
            }

            if (!seenIds.Add(plugin.Id))
            {
                continue;
            }

            discovered.Add(plugin);
        }

        return discovered;
    }
}

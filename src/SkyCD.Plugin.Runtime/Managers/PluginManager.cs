using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using Microsoft.Extensions.Logging;
using SkyCD.Couchbase;
using SkyCD.Couchbase.Repository;
using SkyCD.Translation.Contracts;
using SkyCD.Plugin.Runtime.Collections;
using SkyCD.Plugin.Runtime.Loading;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Ai;
using SkyCD.SDK.Capabilities.AiText;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;

namespace SkyCD.Plugin.Runtime.Managers;

/// <summary>
/// Unified plugin manager for discovery, loading, and capability lookup.
/// </summary>
public sealed class PluginManager(
    ILogger<PluginManager> logger,
    AssembliesListFactory assembliesListFactory,
    DiscoveredPluginFactory discoveredPluginFactory,
    IRepository<PluginDocument> pluginRepository)
{
    private readonly DiscoveredPluginCollection plugins = [];
    private IReadOnlyCollection<DiscoveredPlugin> availablePlugins = [];
    private volatile DiscoveredPlugin[] aiTextPlugins = [];
    private IReadOnlyCollection<PluginLoadContext> previousContexts = [];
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

        var discovered = DiscoverByAssemblyScan(normalizedDirectories, hostVersion, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new PluginDiscovery(discovered, assembliesListFactory.LoadedContexts);
    }

    /// <summary>Swaps the live plugin set to a completed <see cref="BuildDiscovery"/> result.</summary>
    public void ApplyDiscovery(PluginDiscovery discovery)
    {
        ArgumentNullException.ThrowIfNull(discovery);

        RotateLoadContexts(discovery.LoadedContexts);
        availablePlugins = discovery.Discovered;
        UpsertPluginDocuments(MapToPluginDocuments(discovery.Discovered));
        var descriptors = GetPluginDescriptors();
        plugins.Import(discovery.Discovered, descriptors);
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
        var translator = plugins.FirstOrDefault(plugin => plugin.Id == ITranslator.ProviderId)
            ?.Capabilities.OfType<ITranslator>().FirstOrDefault();
        if (translator is not null)
        {
            foreach (var consumer in plugins.Where(plugin =>
                         plugin.RequiredPluginIds.Contains(ITranslator.ProviderId, StringComparer.OrdinalIgnoreCase))
                     .SelectMany(plugin => plugin.Capabilities).OfType<ITranslationConsumer>())
            {
                consumer.InitializeTranslation(translator);
            }
        }
        PluginsChanged?.Invoke(this, EventArgs.Empty);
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
                continue;
            }

            byId[pluginId] = new PluginDocument
            {
                Id = pluginId,
                IsEnabled = isEnabled,
                IsAvailable = false
            };
        }

        foreach (var descriptor in byId.Values)
        {
            pluginRepository.Save(descriptor.Id, descriptor);
        }
    }

    private IReadOnlyCollection<PluginDocument> MapToPluginDocuments(IReadOnlyCollection<DiscoveredPlugin> discovered)
    {
        return new List<PluginDocument>(
            discovered.Select(plugin => plugin.ToDocument())
        );
    }

    private DiscoveredPlugin? DiscoverFromAssembly(Assembly assembly, Version hostVersion)
    {
        try
        {
            var plugin = discoveredPluginFactory.BuildFromAssembly(assembly);

            return !PluginCompatibilityEvaluator.IsCompatible(plugin.MinHostVersion, plugin.MaxHostVersion, hostVersion)
                ? null
                : plugin;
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
        CancellationToken cancellationToken)
    {
        var discovered = new DiscoveredPluginCollection();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var assemblies = assembliesListFactory.BuildFromPaths(directories, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        foreach (var assembly in bundledAssemblies.Concat(assemblies).Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var plugin = DiscoverFromAssembly(assembly, hostVersion);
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

    /// <summary>
    /// Unloads superseded plugin contexts after a fresh discovery. Unload is best effort:
    /// contexts stay alive until the host drops every instance they created, and installs,
    /// updates and removals activate on the next host restart, which the installer enforces.
    /// </summary>
    private void RotateLoadContexts(IReadOnlyCollection<PluginLoadContext> current)
    {
        foreach (var previous in previousContexts)
        {
            if (!current.Contains(previous))
            {
                try
                {
                    previous.Unload();
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception,
                        "A superseded plugin load context could not be unloaded; it stays alive until restart.");
                }
            }
        }

        previousContexts = current;
    }

    private void UpsertPluginDocuments(IReadOnlyCollection<PluginDocument> discovered)
    {
        ArgumentNullException.ThrowIfNull(discovered);

        var existingById = pluginRepository.GetAll()
            .Where(static descriptor => !string.IsNullOrWhiteSpace(descriptor.Id))
            .ToDictionary(static descriptor => descriptor.Id, StringComparer.OrdinalIgnoreCase);

        var discoveredIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var document in discovered)
        {
            if (string.IsNullOrWhiteSpace(document.Id))
            {
                continue;
            }

            discoveredIds.Add(document.Id);
            if (existingById.TryGetValue(document.Id, out var existing))
            {
                document.IsEnabled = (!existing.IsEnabled && !existing.IsAvailable)
                    ? document.IsEnabled
                    : existing.IsEnabled;
            }

            pluginRepository.Save(document.Id, document);
            existingById[document.Id] = document;
        }

        foreach (var existing in existingById.Values.Where(existing => !discoveredIds.Contains(existing.Id)))
        {
            existing.IsAvailable = false;
            pluginRepository.Save(existing.Id, existing);
        }
    }
}

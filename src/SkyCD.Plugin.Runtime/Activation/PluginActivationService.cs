using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Capabilities;
using SkyCD.Plugin.Runtime.Discovery;

namespace SkyCD.Plugin.Runtime.Activation;

/// <summary>
/// Drives <see cref="IActivatablePluginCapability"/> instances across plugin discovery passes. Applying the
/// same pass twice is a no-op, and a capability is never started twice without being stopped in between, so
/// re-running Options cannot open a second watcher or capture loop for one plugin.
/// </summary>
public sealed class PluginActivationService
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<ActiveCapability> active = [];
    private readonly ILogger<PluginActivationService>? logger;

    public PluginActivationService(ILogger<PluginActivationService>? logger = null)
    {
        this.logger = logger;
    }

    /// <summary>Gets the number of capabilities currently started by this service.</summary>
    public int ActiveCount
    {
        get
        {
            lock (active)
            {
                return active.Count;
            }
        }
    }

    /// <summary>
    /// Reconciles running capabilities with the plugins of one discovery pass: stopped plugins are
    /// deactivated, newly discovered capabilities are activated and unchanged instances are kept running.
    /// A failed stop remains tracked and defers replacements from the same plugin until a later pass.
    /// </summary>
    public async Task ApplyAsync(IReadOnlyCollection<DiscoveredPlugin> plugins,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var desired = plugins
                .SelectMany(static plugin => plugin.Capabilities.OfType<IActivatablePluginCapability>()
                    .Select(capability => new ActiveCapability(plugin.Id, capability)))
                .ToArray();

            ActiveCapability[] removed;
            lock (active)
            {
                removed = active
                    .Where(entry => !desired.Any(candidate => ReferenceEquals(candidate.Capability, entry.Capability)))
                    .ToArray();
            }

            var pluginsWithFailedStops = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in removed)
            {
                if (!await TryDeactivateAsync(entry, cancellationToken).ConfigureAwait(false))
                {
                    pluginsWithFailedStops.Add(entry.PluginId);
                }
            }

            foreach (var entry in desired)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (pluginsWithFailedStops.Contains(entry.PluginId))
                {
                    continue;
                }

                lock (active)
                {
                    if (active.Any(existing => ReferenceEquals(existing.Capability, entry.Capability)))
                    {
                        continue;
                    }

                    active.Add(entry);
                }

                try
                {
                    logger?.LogInformation("Activating plugin {PluginId} capability {Capability}.",
                        entry.PluginId, entry.Capability.GetType().FullName);
                    await entry.Capability.ActivateAsync(cancellationToken).ConfigureAwait(false);
                    logger?.LogInformation("Activated plugin {PluginId} capability {Capability}.",
                        entry.PluginId, entry.Capability.GetType().FullName);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    RemoveFromActive(entry);
                    throw;
                }
                catch (Exception exception)
                {
                    RemoveFromActive(entry);
                    logger?.LogWarning(exception,
                        "Plugin '{PluginId}' capability '{Capability}' failed to activate.",
                        entry.PluginId, entry.Capability.GetType().FullName);
                }
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Stops every started capability, leaving unsuccessful stops tracked for a retry.</summary>
    public async Task DeactivateAllAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ActiveCapability[] running;
            lock (active)
            {
                running = active.ToArray();
            }

            foreach (var entry in running)
            {
                await TryDeactivateAsync(entry, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<bool> TryDeactivateAsync(ActiveCapability entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            logger?.LogInformation("Deactivating plugin {PluginId} capability {Capability}.",
                entry.PluginId, entry.Capability.GetType().FullName);
            await entry.Capability.DeactivateAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger?.LogWarning(exception,
                "Plugin '{PluginId}' capability '{Capability}' failed to deactivate.",
                entry.PluginId, entry.Capability.GetType().FullName);
            return false;
        }

        RemoveFromActive(entry);
        logger?.LogInformation("Deactivated plugin {PluginId} capability {Capability}.",
            entry.PluginId, entry.Capability.GetType().FullName);
        return true;
    }

    private void RemoveFromActive(ActiveCapability entry)
    {
        lock (active)
        {
            active.Remove(entry);
        }
    }

    private sealed class ActiveCapability(string pluginId, IActivatablePluginCapability capability)
    {
        public string PluginId { get; } = pluginId;
        public IActivatablePluginCapability Capability { get; } = capability;
    }
}

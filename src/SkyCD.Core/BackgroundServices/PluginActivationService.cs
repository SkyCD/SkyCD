using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.Plugin.Runtime.Discovery;

namespace SkyCD.Core.BackgroundServices;

/// <summary>
/// Reconciles plugin background workers with the shared application host. Applying the
/// same pass twice is a no-op, and a capability is never started twice without being stopped in between, so
/// re-running Options cannot open a second watcher or capture loop for one plugin.
/// </summary>
public sealed class PluginActivationService
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<ActiveCapability> active = [];
    private readonly AppBackgroundServiceHost backgroundServices;
    private readonly ILogger<PluginActivationService>? logger;

    public PluginActivationService(AppBackgroundServiceHost backgroundServices, ILogger<PluginActivationService>? logger = null)
    {
        this.backgroundServices = backgroundServices;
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
                .SelectMany(plugin => plugin.Capabilities
                    .Where(static capability => capability is not ILiveSource &&
                                                (capability is IBackgroundService or IActivatablePluginCapability))
                    .Select(capability => new ActiveCapability(plugin.Id, capability, RemoveFromActive)))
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
                    if (!await backgroundServices.AttachAsync(entry, cancellationToken).ConfigureAwait(false))
                    {
                        RemoveFromActive(entry);
                        continue;
                    }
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
            await backgroundServices.DetachAsync(entry, cancellationToken).ConfigureAwait(false);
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

    private sealed class ActiveCapability(string pluginId, IPluginCapability capability,
        Action<ActiveCapability> onStopped) : IBackgroundService
    {
        public string PluginId { get; } = pluginId;
        public IPluginCapability Capability { get; } = capability;

        public Task StartAsync(CancellationToken cancellationToken) =>
            Capability is IBackgroundService worker
                ? worker.StartAsync(cancellationToken)
                : ((IActivatablePluginCapability)Capability).ActivateAsync(cancellationToken);

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            var stop = Capability is IBackgroundService worker
                ? worker.StopAsync(cancellationToken)
                : ((IActivatablePluginCapability)Capability).DeactivateAsync(cancellationToken);
            await stop.ConfigureAwait(false);
            onStopped(this);
        }
    }
}

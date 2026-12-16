using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Plugins;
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
    private readonly List<ActiveWorker> active = [];
    private readonly AppBackgroundServiceHost backgroundServices;
    private readonly ILogger<PluginActivationService>? logger;

    public PluginActivationService(AppBackgroundServiceHost backgroundServices, ILogger<PluginActivationService>? logger = null)
    {
        this.backgroundServices = backgroundServices;
        this.logger = logger;
    }

    /// <summary>Gets the number of workers attached by this service.</summary>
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
                .SelectMany(plugin => plugin.Capabilities.OfType<IActivatablePluginCapability>().Cast<object>()
                    .Concat(plugin.BackgroundTasks)
                    .Select(worker => new ActiveWorker(plugin.Id, worker, RemoveFromActive, logger)))
                .ToArray();

            ActiveWorker[] removed;
            lock (active)
            {
                removed = active
                    .Where(entry => !desired.Any(candidate => ReferenceEquals(candidate.Worker, entry.Worker)))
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
                    if (active.Any(existing => ReferenceEquals(existing.Worker, entry.Worker)))
                    {
                        continue;
                    }

                    active.Add(entry);
                }

                try
                {
                    logger?.LogInformation("Activating plugin {PluginId} worker {Worker}.",
                        entry.PluginId, entry.Worker.GetType().FullName);
                    if (!await backgroundServices.AttachAsync(entry, cancellationToken).ConfigureAwait(false))
                    {
                        RemoveFromActive(entry);
                        continue;
                    }
                    logger?.LogInformation("Activated plugin {PluginId} worker {Worker}.",
                        entry.PluginId, entry.Worker.GetType().FullName);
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
                        "Plugin '{PluginId}' worker '{Worker}' failed to activate.",
                        entry.PluginId, entry.Worker.GetType().FullName);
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
            ActiveWorker[] running;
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

    private async Task<bool> TryDeactivateAsync(ActiveWorker entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            logger?.LogInformation("Deactivating plugin {PluginId} worker {Worker}.",
                entry.PluginId, entry.Worker.GetType().FullName);
            await backgroundServices.DetachAsync(entry, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger?.LogWarning(exception,
                "Plugin '{PluginId}' worker '{Worker}' failed to deactivate.",
                entry.PluginId, entry.Worker.GetType().FullName);
            return false;
        }

        logger?.LogInformation("Deactivated plugin {PluginId} worker {Worker}.",
            entry.PluginId, entry.Worker.GetType().FullName);
        return true;
    }

    private void RemoveFromActive(ActiveWorker entry)
    {
        lock (active)
        {
            active.Remove(entry);
        }
    }

    private sealed class ActiveWorker(string pluginId, object worker, Action<ActiveWorker> onStopped,
        ILogger<PluginActivationService>? logger) : IAppBackgroundService
    {
        private readonly ScheduledBackgroundTask? scheduled = worker is IBackgroundTask task
            ? new ScheduledBackgroundTask(pluginId, task, logger)
            : null;

        public string PluginId { get; } = pluginId;
        public object Worker { get; } = worker;

        public Task StartAsync(CancellationToken cancellationToken) =>
            scheduled?.StartAsync(cancellationToken) ??
            ((IActivatablePluginCapability)Worker).ActivateAsync(cancellationToken);

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            var stop = scheduled?.StopAsync(cancellationToken) ??
                ((IActivatablePluginCapability)Worker).DeactivateAsync(cancellationToken);
            await stop.ConfigureAwait(false);
            onStopped(this);
        }
    }
}

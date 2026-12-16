using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Plugins;

namespace SkyCD.Core.BackgroundServices;

/// <summary>
/// Owns the in-process background services: starts them in registration order on a background
/// context and stops them in reverse order with a bounded total drain timeout. Failures are
/// logged and never prevent application exit.
/// </summary>
public sealed class AppBackgroundServiceHost
{
    public static readonly TimeSpan DefaultShutdownTimeout = TimeSpan.FromSeconds(5);

    private readonly IReadOnlyList<IAppBackgroundService> services;
    private readonly ILogger<AppBackgroundServiceHost>? logger;
    private readonly TimeSpan shutdownTimeout;
    private readonly Lock sync = new();
    private readonly List<IAppBackgroundService> attachedServices = [];
    private readonly ConditionalWeakTable<IAppBackgroundService, SemaphoreSlim> serviceGates = new();
    private bool startRequested;
    private bool stopRequested;

    public AppBackgroundServiceHost(
        IEnumerable<IAppBackgroundService> services,
        ILogger<AppBackgroundServiceHost>? logger = null,
        TimeSpan? shutdownTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        this.services = services.ToArray();
        this.logger = logger;
        this.shutdownTimeout = shutdownTimeout ?? DefaultShutdownTimeout;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(this.shutdownTimeout, TimeSpan.Zero);
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (startRequested || stopRequested)
            {
                return;
            }

            startRequested = true;
        }

        await Task.Run(async () =>
        {
            foreach (var service in services)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await AttachAsync(service, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    logger?.LogError(exception, "Background service {Service} failed to start.", ServiceName(service));
                }
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Schedules a task and returns a registration that stops it when disposed.</summary>
    public Task<IAsyncDisposable> AttachTaskAsync(IBackgroundTask task, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (task is IPluginCapability)
        {
            throw new ArgumentException("A background task must be separate from plugin capabilities.", nameof(task));
        }

        var owner = task.GetType().Assembly.GetName().Name ?? task.GetType().Name;
        return AttachTaskAsync(new ScheduledBackgroundTask(owner, task, logger), cancellationToken);
    }

    private async Task<IAsyncDisposable> AttachTaskAsync(ScheduledBackgroundTask worker, CancellationToken cancellationToken)
    {
        if (!await AttachAsync(worker, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The background task host is shutting down.");
        }

        return new TaskRegistration(this, worker);
    }

    /// <summary>
    /// Starts and tracks a worker until it is detached or the application shuts down.
    /// Returns false if shutdown has begun. Workers that support applying updated settings can opt
    /// into calling their start method again while attached.
    /// </summary>
    public async Task<bool> AttachAsync(IAppBackgroundService service, CancellationToken cancellationToken = default,
        bool reapply = false)
    {
        var gate = serviceGates.GetValue(service, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            bool alreadyAttached;
            lock (sync)
            {
                if (stopRequested)
                {
                    return false;
                }

                alreadyAttached = attachedServices.Contains(service, ReferenceEqualityComparer.Instance);
                if (!alreadyAttached)
                {
                    attachedServices.Add(service);
                }
            }

            try
            {
                if (!alreadyAttached || reapply)
                {
                    await service.StartAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            catch
            {
                if (!alreadyAttached)
                {
                    RemoveAttachment(service);
                }

                throw;
            }

            lock (sync)
            {
                if (!stopRequested)
                {
                    return true;
                }
            }

            // The shutdown pass may have timed out waiting for this worker to start.
            using var timeout = new CancellationTokenSource(shutdownTimeout);
            await StopWorkerAsync(service, timeout.Token).ConfigureAwait(false);
            return false;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Stops a worker and removes it from the shutdown order after it stops successfully.</summary>
    public async Task DetachAsync(IAppBackgroundService service, CancellationToken cancellationToken = default)
    {
        var gate = serviceGates.GetValue(service, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            lock (sync)
            {
                if (!attachedServices.Contains(service, ReferenceEqualityComparer.Instance))
                {
                    return;
                }
            }

            await StopWorkerAsync(service, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task StopWorkerAsync(IAppBackgroundService service, CancellationToken cancellationToken)
    {
        await service.StopAsync(cancellationToken).ConfigureAwait(false);
        RemoveAttachment(service);
    }

    private void RemoveAttachment(IAppBackgroundService service)
    {
        lock (sync)
        {
            attachedServices.RemoveAll(candidate => ReferenceEquals(candidate, service));
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        IAppBackgroundService[] toStop;
        lock (sync)
        {
            stopRequested = true;
            toStop = attachedServices.AsEnumerable().Reverse().ToArray();
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(shutdownTimeout);
        var drainToken = timeout.Token;

        foreach (var service in toStop)
        {
            if (timeout.IsCancellationRequested)
            {
                logger?.LogWarning(
                    "Background service shutdown timed out after {Timeout}; {Service} and the remaining services were not stopped.",
                    shutdownTimeout, ServiceName(service));
                break;
            }

            var stopTask = Task.Run(() => DetachAsync(service, drainToken), CancellationToken.None);
            var completed = await Task.WhenAny(stopTask, Task.Delay(Timeout.Infinite, drainToken)).ConfigureAwait(false);
            if (completed != stopTask)
            {
                _ = stopTask.ContinueWith(
                    static task => _ = task.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
                logger?.LogWarning(
                    "Background service {Service} did not stop within {Timeout}.", ServiceName(service), shutdownTimeout);
                break;
            }

            try
            {
                await stopTask.ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                logger?.LogError(exception, "Background service {Service} failed to stop.", ServiceName(service));
            }
        }
    }

    private static string ServiceName(IAppBackgroundService service) => service.GetType().FullName ?? service.GetType().Name;

    private sealed class TaskRegistration(AppBackgroundServiceHost host, ScheduledBackgroundTask worker) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(host.DetachAsync(worker));
    }
}

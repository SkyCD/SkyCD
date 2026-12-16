using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Plugins;

namespace SkyCD.Core.BackgroundServices;

internal sealed class ScheduledPluginTask(string pluginId, IBackgroundTask task, ILogger? logger)
    : IAppBackgroundService
{
    private CancellationTokenSource? lifetime;
    private Task? execution;
    private Task? cancellation;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var interval = task.RescheduleInterval;
        ArgumentOutOfRangeException.ThrowIfNegative(interval);
        var source = new CancellationTokenSource();
        lifetime = source;
        execution = Task.Run(() => RunAsync(interval, source.Token));
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (lifetime is not { } source || execution is not { } running)
        {
            return;
        }

        cancellation ??= source.CancelAsync();
        await Task.WhenAll(cancellation, running).WaitAsync(cancellationToken).ConfigureAwait(false);
        source.Dispose();
        lifetime = null;
        execution = null;
        cancellation = null;
    }

    private async Task RunAsync(int interval, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await task.RunAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException ||
                                                   !cancellationToken.IsCancellationRequested)
                {
                    logger?.LogError(exception, "Background task {Task} from plugin {PluginId} failed.",
                        task.GetType().FullName, pluginId);
                }

                if (interval == 0)
                {
                    return;
                }

                // Timer delays have a smaller range than the SDK's interval in seconds.
                for (var remaining = interval; remaining > 0;)
                {
                    var delay = Math.Min(remaining, 24 * 60 * 60);
                    await Task.Delay(TimeSpan.FromSeconds(delay), cancellationToken).ConfigureAwait(false);
                    remaining -= delay;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }
}

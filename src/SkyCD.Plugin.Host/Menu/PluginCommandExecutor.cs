using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Plugins;

namespace SkyCD.Plugin.Host.Menu;

/// <summary>Runs a plugin UI command with the host's cancellation and timeout policy.</summary>
internal static class PluginCommandExecutor
{
    public static async Task<MenuCommandExecutionResult> ExecuteAsync(
        IPluginCapability owner, string commandId, string surface, Func<CancellationToken, Task> execute,
        TimeSpan timeout, CancellationToken cancellationToken = default, Func<bool>? isTimeoutSuspended = null,
        ILogger? logger = null, Func<Exception, string?>? translateException = null)
    {
        using var timeoutCts = new CancellationTokenSource();
        using var monitorCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var monitor = Task.CompletedTask;
        if (isTimeoutSuspended is null || timeout == Timeout.InfiniteTimeSpan)
        {
            timeoutCts.CancelAfter(timeout);
        }
        else
        {
            monitor = TrackTimeoutAsync(timeout, isTimeoutSuspended, timeoutCts, monitorCancellation.Token);
        }
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            logger?.LogInformation("Executing plugin command {CommandId} from {PluginType}.",
                commandId, owner.GetType().FullName);
            var execution = execute(linkedCts.Token);
            // The plugin task may fault after the host stops waiting.
            _ = execution.ContinueWith(static task => _ = task.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            linkedCts.Token.ThrowIfCancellationRequested();
            await execution.WaitAsync(linkedCts.Token);
            logger?.LogInformation("Plugin command {CommandId} completed.", commandId);
            return new MenuCommandExecutionResult { Success = true };
        }
        catch (OperationCanceledException exception) when (timeoutCts.IsCancellationRequested)
        {
            logger?.LogWarning("Plugin command {CommandId} did not complete (timeout: {TimedOut}).",
                commandId, timeoutCts.IsCancellationRequested);
            PluginFailure.Publish(owner.GetType(), surface, exception);
            return new MenuCommandExecutionResult
            {
                Success = false,
                TimedOut = true,
                Error = $"Command '{commandId}' timed out."
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger?.LogInformation("Plugin command {CommandId} was canceled.", commandId);
            throw;
        }
        catch (Exception exception)
        {
            logger?.LogWarning("Plugin command {CommandId} did not complete (timeout: {TimedOut}).",
                commandId, timeoutCts.IsCancellationRequested);
            PluginFailure.Publish(owner.GetType(), surface, exception);
            return new MenuCommandExecutionResult
            {
                Success = false,
                Error = translateException?.Invoke(exception) ?? "The plugin command failed."
            };
        }
        finally
        {
            monitorCancellation.Cancel();
            await monitor;
        }
    }

    private static async Task TrackTimeoutAsync(TimeSpan remaining, Func<bool> isTimeoutSuspended,
        CancellationTokenSource timeout, CancellationToken cancellationToken)
    {
        var interval = TimeSpan.FromMilliseconds(50);
        var previousTime = Stopwatch.GetTimestamp();
        var wasSuspended = isTimeoutSuspended();

        try
        {
            while (true)
            {
                if (!wasSuspended && remaining <= TimeSpan.Zero)
                {
                    timeout.Cancel();
                    return;
                }

                await Task.Delay(wasSuspended || remaining > interval ? interval : remaining, cancellationToken);
                var now = Stopwatch.GetTimestamp();
                var suspended = isTimeoutSuspended();

                // Check on the caller's UI context so dialogs and progress can suspend the execution budget.
                // Exclude the sample interval in which the execution budget was suspended or resumed.
                if (!wasSuspended && !suspended)
                {
                    remaining -= Stopwatch.GetElapsedTime(previousTime, now);
                }

                previousTime = now;
                wasSuspended = suspended;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

}

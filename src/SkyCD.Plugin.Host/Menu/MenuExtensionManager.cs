using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Plugins;

namespace SkyCD.Plugin.Host.Menu;

/// <summary>
/// Host facade for menu contribution discovery and guarded command execution.
/// </summary>
public sealed class MenuExtensionManager(IEnumerable<IMenuPluginCapability> menuCapabilities,
    ILogger<MenuExtensionManager>? logger = null,
    Func<IMenuPluginCapability, Exception, string?>? translateException = null)
{
    private readonly IReadOnlyList<(IMenuPluginCapability Capability, MenuContribution Contribution)> _bindings =
        BuildBindings(menuCapabilities);

    private static IReadOnlyList<(IMenuPluginCapability Capability, MenuContribution Contribution)> BuildBindings(
        IEnumerable<IMenuPluginCapability> capabilities)
    {
        var bindings = new List<(IMenuPluginCapability Capability, MenuContribution Contribution)>();
        foreach (var capability in capabilities)
        {
            try
            {
                bindings.AddRange(capability.GetMenuContributions().Select(contribution => (capability, contribution)));
            }
            catch (Exception exception)
            {
                // One stale or faulty plugin must not stop the host from starting.
                PluginFailure.Publish(capability.GetType(), "menu", exception);
            }
        }

        // Resolve ownership before filtering by location so every surface sees the same admitted commands.
        return bindings.GroupBy(binding => binding.Contribution.CommandId, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.All(binding => ReferenceEquals(binding.Capability, group.First().Capability)))
            .SelectMany(group => group)
            .ToArray();
    }

    public IReadOnlyList<MenuContribution> GetMenuContributions(string? location = null)
    {
        var contributions = _bindings.Select(binding => binding.Contribution);

        if (!string.IsNullOrWhiteSpace(location))
        {
            contributions = contributions.Where(contribution =>
                contribution.Location.Equals(location, StringComparison.OrdinalIgnoreCase));
        }

        return contributions
            .DistinctBy(static contribution => contribution.CommandId, StringComparer.OrdinalIgnoreCase)
            .OrderBy(contribution => contribution.Order)
            .ThenBy(contribution => contribution.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Evaluates a contribution's availability and isolates faults in the plugin callback.</summary>
    public bool CanExecute(MenuContribution contribution, MenuCommandAvailabilityContext context)
    {
        try
        {
            return contribution.CanExecute?.Invoke(context) ?? true;
        }
        catch (Exception exception)
        {
            if (GetCommandOwner(contribution.CommandId) is { } owner)
            {
                PluginFailure.Publish(owner.GetType(), "menu", exception);
            }

            return false;
        }
    }

    public async Task<MenuCommandExecutionResult> ExecuteAsync(
        string commandId,
        MenuCommandContext context,
        TimeSpan timeout,
        CancellationToken cancellationToken = default, Func<bool>? isTimeoutSuspended = null)
    {
        var (matchingCapability, contribution) = FindBinding(commandId);
        if (matchingCapability is null || contribution is null)
        {
            return new MenuCommandExecutionResult
            {
                Success = false,
                Error = $"Command '{commandId}' was not found."
            };
        }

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
            logger?.LogInformation("Executing plugin menu command {CommandId} from {PluginType}.",
                contribution.CommandId, matchingCapability.GetType().FullName);
            var execution = matchingCapability.ExecuteMenuCommandAsync(contribution.CommandId, context, linkedCts.Token);
            // The plugin task may fault after the host stops waiting.
            _ = execution.ContinueWith(static task => _ = task.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            linkedCts.Token.ThrowIfCancellationRequested();
            await execution.WaitAsync(linkedCts.Token);
            logger?.LogInformation("Plugin menu command {CommandId} completed.", contribution.CommandId);
            return new MenuCommandExecutionResult { Success = true };
        }
        catch (OperationCanceledException exception) when (timeoutCts.IsCancellationRequested)
        {
            logger?.LogWarning("Plugin menu command {CommandId} did not complete (timeout: {TimedOut}).",
                contribution.CommandId, timeoutCts.IsCancellationRequested);
            PluginFailure.Publish(matchingCapability.GetType(), "menu", exception);
            return new MenuCommandExecutionResult
            {
                Success = false,
                TimedOut = true,
                Error = $"Command '{commandId}' timed out."
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger?.LogInformation("Plugin menu command {CommandId} was canceled.", contribution.CommandId);
            throw;
        }
        catch (Exception exception)
        {
            logger?.LogWarning("Plugin menu command {CommandId} did not complete (timeout: {TimedOut}).",
                contribution.CommandId, timeoutCts.IsCancellationRequested);
            PluginFailure.Publish(matchingCapability.GetType(), "menu", exception);
            return new MenuCommandExecutionResult
            {
                Success = false,
                Error = translateException?.Invoke(matchingCapability, exception) ?? "The plugin command failed."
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

    /// <summary>Returns the unique capability that owns an admitted menu command.</summary>
    public IMenuPluginCapability? GetCommandOwner(string commandId) => FindBinding(commandId).Capability;

    /// <summary>Returns the contribution for an admitted menu command.</summary>
    public MenuContribution? GetCommandContribution(string commandId) => FindBinding(commandId).Contribution;

    private (IMenuPluginCapability? Capability, MenuContribution? Contribution) FindBinding(string commandId) =>
        _bindings.FirstOrDefault(binding =>
            StringComparer.OrdinalIgnoreCase.Equals(binding.Contribution.CommandId, commandId));
}

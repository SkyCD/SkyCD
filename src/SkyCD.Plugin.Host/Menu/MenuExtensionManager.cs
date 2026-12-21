using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Models;

namespace SkyCD.Plugin.Host.Menu;

/// <summary>
/// Host facade for menu contribution discovery and guarded command execution.
/// </summary>
public sealed class MenuExtensionManager
{
    private sealed record Binding(IMenuPluginCapability Capability, IMenuItem Item, IReadOnlyList<Binding> Children);

    private readonly IReadOnlyList<IMenuPluginCapability> capabilities;
    private readonly IReadOnlyList<Binding> menuRoots;
    private readonly IReadOnlyList<Binding> contextRoots;
    private readonly IReadOnlyList<Binding> menuBindings;
    private readonly IReadOnlyList<Binding> contextBindings;
    private readonly ILogger<MenuExtensionManager>? logger;
    private readonly Func<IMenuPluginCapability, Exception, string?>? translateException;

    public MenuExtensionManager(IEnumerable<IMenuPluginCapability> menuCapabilities,
        ILogger<MenuExtensionManager>? logger = null,
        Func<IMenuPluginCapability, Exception, string?>? translateException = null)
    {
        this.logger = logger;
        this.translateException = translateException;
        capabilities = menuCapabilities.ToArray();
        var main = new List<Binding>();
        var context = new List<Binding>();
        foreach (var capability in capabilities)
        {
            Discover(capability, () => capability.MenuContributions, main);
            Discover(capability, () => capability.ContextMenuContributions, context);
        }

        var admitted = Flatten(main).Concat(Flatten(context))
            .GroupBy(binding => binding.Item.CommandId, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.All(binding => ReferenceEquals(binding.Capability, group.First().Capability)))
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        menuRoots = Filter(main, admitted);
        contextRoots = Filter(context, admitted);
        menuBindings = Flatten(menuRoots).ToArray();
        contextBindings = Flatten(contextRoots).ToArray();
    }

    private static void Discover(IMenuPluginCapability capability,
        Func<IReadOnlyCollection<IPositionedMenuItem>> contributions, List<Binding> target)
    {
        try
        {
            target.AddRange(contributions().Select(item => Bind(capability, item, new HashSet<IMenuItem>(ReferenceEqualityComparer.Instance))).ToArray());
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(capability.GetType(), "menu", exception);
        }
    }

    private static Binding Bind(IMenuPluginCapability capability, IMenuItem item, HashSet<IMenuItem> ancestors)
    {
        if (!ancestors.Add(item)) throw new InvalidOperationException("Menu items cannot contain themselves.");
        var children = item.Submenus.Select(child => Bind(capability, child, ancestors)).ToArray();
        ancestors.Remove(item);
        return new Binding(capability, item, children);
    }

    private static IReadOnlyList<Binding> Filter(IEnumerable<Binding> bindings, HashSet<string> admitted) =>
        bindings.Where(binding => admitted.Contains(binding.Item.CommandId))
            .Select(binding => binding with { Children = Filter(binding.Children, admitted) }).ToArray();

    private static IEnumerable<Binding> Flatten(IEnumerable<Binding> bindings)
    {
        foreach (var binding in bindings)
        {
            yield return binding;
            foreach (var child in Flatten(binding.Children)) yield return child;
        }
    }

    public MenuExtensionManager Refresh() => new(capabilities, logger, translateException);

    public IReadOnlyList<IPositionedMenuItem> GetMenuContributions(string? location = null) =>
        GetRoots(menuRoots, location);

    public IReadOnlyList<IPositionedMenuItem> GetContextMenuContributions() => GetRoots(contextRoots, null);

    private static IReadOnlyList<IPositionedMenuItem> GetRoots(IEnumerable<Binding> roots, string? location) =>
        roots.Select(binding => (IPositionedMenuItem)binding.Item)
            .Where(item => location is null || item.Location.Equals(location, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(item => item.CommandId, StringComparer.OrdinalIgnoreCase)
            .OrderBy(item => item.Order).ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase).ToArray();

    public IReadOnlyList<IMenuItem> GetSubmenus(IMenuItem item, bool fromContextMenu = false) =>
        (fromContextMenu ? contextBindings : menuBindings).FirstOrDefault(binding => ReferenceEquals(binding.Item, item))
            ?.Children.Select(binding => binding.Item).ToArray() ?? [];

    public Task<bool> IsEnabledAsync(IMenuItem item, ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        EvaluateAsync(item, () => item.IsEnabledAsync(catalog, selection));

    public Task<bool> IsVisibleAsync(IMenuItem item, ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        EvaluateAsync(item, () => item.IsVisibleAsync(catalog, selection));

    private async Task<bool> EvaluateAsync(IMenuItem item, Func<Task<bool>> evaluate)
    {
        try { return await evaluate(); }
        catch (Exception exception)
        {
            if (GetCommandOwner(item.CommandId) is { } owner)
                PluginFailure.Publish(owner.GetType(), "menu", exception);
            return false;
        }
    }

    public async Task<MenuCommandExecutionResult> ExecuteAsync(
        string commandId,
        ICatalog catalog,
        IReadOnlyCollection<CatalogItem> selection,
        TimeSpan timeout,
        CancellationToken cancellationToken = default, Func<bool>? isTimeoutSuspended = null, bool fromContextMenu = false)
    {
        var binding = FindOwner(commandId, fromContextMenu);
        if (binding is null)
        {
            return new MenuCommandExecutionResult
            {
                Success = false,
                Error = $"Command '{commandId}' was not found."
            };
        }

        var matchingCapability = binding.Capability;
        var admittedCommandId = binding.Item.CommandId;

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
                admittedCommandId, matchingCapability.GetType().FullName);
            var execution = binding.Item.ExecuteAsync(catalog, selection, linkedCts.Token);
            // The plugin task may fault after the host stops waiting.
            _ = execution.ContinueWith(static task => _ = task.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            linkedCts.Token.ThrowIfCancellationRequested();
            await execution.WaitAsync(linkedCts.Token);
            logger?.LogInformation("Plugin menu command {CommandId} completed.", admittedCommandId);
            return new MenuCommandExecutionResult { Success = true };
        }
        catch (OperationCanceledException exception) when (timeoutCts.IsCancellationRequested)
        {
            logger?.LogWarning("Plugin menu command {CommandId} did not complete (timeout: {TimedOut}).",
                admittedCommandId, timeoutCts.IsCancellationRequested);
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
            logger?.LogInformation("Plugin menu command {CommandId} was canceled.", admittedCommandId);
            throw;
        }
        catch (Exception exception)
        {
            logger?.LogWarning("Plugin menu command {CommandId} did not complete (timeout: {TimedOut}).",
                admittedCommandId, timeoutCts.IsCancellationRequested);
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
    public IMenuPluginCapability? GetCommandOwner(string commandId) => FindOwner(commandId)?.Capability;

    public IMenuItem? GetCommandContribution(string commandId) => Find(menuBindings, commandId)?.Item;

    public IMenuItem? GetContextMenuContribution(string commandId) => Find(contextBindings, commandId)?.Item;

    private static Binding? Find(IEnumerable<Binding> bindings, string commandId) =>
        bindings.FirstOrDefault(binding => StringComparer.OrdinalIgnoreCase.Equals(binding.Item.CommandId, commandId));

    private Binding? FindOwner(string commandId, bool fromContextMenu = false) =>
        fromContextMenu ? Find(contextBindings, commandId) ?? Find(menuBindings, commandId)
            : Find(menuBindings, commandId) ?? Find(contextBindings, commandId);
}

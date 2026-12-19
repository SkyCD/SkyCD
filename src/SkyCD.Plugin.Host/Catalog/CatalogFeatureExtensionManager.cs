using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Toolbars;
using SkyCD.SDK.Models;

namespace SkyCD.Plugin.Host.Catalog;

/// <summary>
/// Host facade that aggregates catalog feature contributions (decorations, details columns, advanced-search
/// fields, per-entry commands and per-entry Properties tabs) from every enabled feature plugin and isolates
/// a failing plugin from the rest. It is domain-neutral: no specific feature is referenced.
/// </summary>
public sealed class CatalogFeatureExtensionManager
{
    private readonly IReadOnlyList<ICatalogFeaturePluginCapability> _capabilities;

    /// <summary>Raised when any contributing plugin signals that its derived data changed.</summary>
    public event EventHandler? DataChanged;

    /// <summary>Raised when a contributing plugin asks the host to open one of its entry details tabs.</summary>
    public event EventHandler<EntryDetailsTabRequestEventArgs>? DetailsTabRequested;

    public CatalogFeatureExtensionManager(IEnumerable<ICatalogFeaturePluginCapability> catalogFeatureCapabilities)
    {
        _capabilities = catalogFeatureCapabilities.ToList();
        foreach (var capability in _capabilities)
        {
            capability.DataChanged += OnCapabilityDataChanged;
            capability.DetailsTabRequested += OnCapabilityDetailsTabRequested;
        }
    }

    /// <summary>Computes decorations across all plugins for the given entries, in one pass per plugin.</summary>
    public IReadOnlyList<EntryDecoration> GetDecorations(IReadOnlyList<CatalogItem> entries)
    {
        var decorations = new List<EntryDecoration>();
        foreach (var capability in _capabilities)
        {
            try
            {
                decorations.AddRange(capability.GetEntryDecorations(entries));
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(capability.GetType(), "catalog", exception);
            }
        }

        return decorations;
    }

    /// <summary>Gets every contributed details column, de-duplicated by key and ordered.</summary>
    public IReadOnlyList<DetailsColumnContribution> GetDetailsColumns() => Aggregate(
        static capability => capability.GetDetailsColumns(),
        static column => column.Key,
        static column => column.Order);

    /// <summary>Gets every contributed advanced-search field, de-duplicated by key and ordered by title.</summary>
    public IReadOnlyList<AdvancedSearchFieldContribution> GetAdvancedSearchFields()
    {
        var fields = new List<AdvancedSearchFieldContribution>();
        foreach (var capability in _capabilities)
        {
            try
            {
                fields.AddRange(capability.GetAdvancedSearchFields());
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(capability.GetType(), "catalog", exception);
            }
        }

        return fields
            .DistinctBy(static field => field.Key, StringComparer.OrdinalIgnoreCase)
            .OrderBy(static field => field.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Gets every contributed per-entry command, de-duplicated by id and ordered.</summary>
    public IReadOnlyList<EntryCommandContribution> GetEntryCommands() => Aggregate(
        static capability => capability.GetEntryCommands()
            .Select(command => GuardApplicability(command, capability.GetType())).ToArray(),
        static command => command.CommandId,
        static command => command.Order);

    private static EntryCommandContribution GuardApplicability(EntryCommandContribution command, Type capabilityType)
    {
        if (command.AppliesTo is not { } appliesTo)
        {
            return command;
        }

        return command with
        {
            AppliesTo = entry =>
            {
                try
                {
                    return appliesTo(entry);
                }
                catch (Exception exception)
                {
                    PluginFailure.Publish(capabilityType, "catalog", exception);
                    return false;
                }
            }
        };
    }

    public IReadOnlyList<ToolbarContribution> GetToolbars() =>
        GetOwnedToolbars().Select(binding => binding.Toolbar).ToArray();

    /// <summary>Returns commands bound to the capability that contributed the toolbar.</summary>
    public IReadOnlyList<(
        ToolbarButtonContribution Button,
        EntryCommandContribution Command,
        Func<IReadOnlyList<CatalogItem>, CancellationToken, Task<bool>> ExecuteAsync)> GetToolbarCommands(string toolbarId)
    {
        var binding = GetOwnedToolbars().FirstOrDefault(candidate =>
            StringComparer.OrdinalIgnoreCase.Equals(candidate.Toolbar.Id, toolbarId));
        if (binding is null)
        {
            return [];
        }

        return binding.Toolbar.Buttons.DistinctBy(button => button.CommandId, StringComparer.OrdinalIgnoreCase)
            .Select(button =>
            {
                var command = GuardApplicability(binding.Commands[button.CommandId], binding.Owner.GetType());
                Func<IReadOnlyList<CatalogItem>, CancellationToken, Task<bool>> executeAsync =
                    (entries, token) => ExecuteToolbarCommandAsync(binding.Owner, command, entries, token);
                return (button, command, executeAsync);
            }).ToArray();
    }

    private IReadOnlyList<OwnedToolbar> GetOwnedToolbars()
    {
        var commandsByOwner = new Dictionary<ICatalogFeaturePluginCapability,
            IReadOnlyDictionary<string, EntryCommandContribution>>(ReferenceEqualityComparer.Instance);
        foreach (var owner in _capabilities.Distinct<ICatalogFeaturePluginCapability>(ReferenceEqualityComparer.Instance))
        {
            try
            {
                commandsByOwner.Add(owner, owner.GetEntryCommands()
                    .DistinctBy(command => command.CommandId, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(command => command.CommandId, StringComparer.OrdinalIgnoreCase));
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(owner.GetType(), "catalog", exception);
            }
        }

        var ambiguousIds = commandsByOwner.Values.SelectMany(commands => commands.Keys)
            .GroupBy(id => id, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Skip(1).Any())
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return Aggregate(
            owner => commandsByOwner.TryGetValue(owner, out var commands)
                ? owner.GetToolbars().Select(toolbar => new OwnedToolbar(
                    toolbar with
                    {
                        Buttons = toolbar.Buttons.Where(button =>
                            commands.ContainsKey(button.CommandId) && !ambiguousIds.Contains(button.CommandId)).ToArray()
                    },
                    owner,
                    commands)).ToArray()
                : [],
            static binding => binding.Toolbar.Id,
            static binding => binding.Toolbar.Order);
    }

    private static async Task<bool> ExecuteToolbarCommandAsync(
        ICatalogFeaturePluginCapability owner, EntryCommandContribution command, IReadOnlyList<CatalogItem> entries,
        CancellationToken cancellationToken)
    {
        try
        {
            return CanExecute(command, entries)
                && await owner.ExecuteEntryCommandAsync(command.CommandId, entries, cancellationToken)
                    .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(owner.GetType(), "catalog", exception);
            return false;
        }
    }

    private sealed record OwnedToolbar(
        ToolbarContribution Toolbar,
        ICatalogFeaturePluginCapability Owner,
        IReadOnlyDictionary<string, EntryCommandContribution> Commands);

    public static bool CanExecute(EntryCommandContribution command, IReadOnlyList<CatalogItem> entries) =>
        entries.Count > 0 && (command.AppliesTo is not { } predicate || entries.All(predicate));

    /// <summary>Gets every contributed Properties tab for the entry, de-duplicated by key and ordered.</summary>
    public IReadOnlyList<EntryDetailsTabContribution> GetEntryDetailsTabs(CatalogItem entry) => Aggregate(
        capability => capability.GetEntryDetailsTabs(entry),
        static tab => tab.Key,
        static tab => tab.Order);

    /// <summary>Runs a contributed command on the owning plugin and reports whether the host should refresh.</summary>
    public Task<bool> ExecuteEntryCommandAsync(
        string commandId,
        CatalogItem entry,
        CancellationToken cancellationToken = default) =>
        ExecuteEntryCommandAsync(commandId, [entry], cancellationToken);

    public Task<bool> ExecuteEntryCommandAsync(string commandId, IReadOnlyList<CatalogItem> entries,
        CancellationToken cancellationToken = default) =>
        ExecuteEntryCommandAsync(_capabilities, commandId, entries, cancellationToken);

    /// <summary>Looks up an entry command only within its registered capability.</summary>
    public EntryCommandContribution? GetOwnedEntryCommand(ICatalogFeaturePluginCapability owner, string commandId)
    {
        if (!_capabilities.Contains(owner, ReferenceEqualityComparer.Instance))
        {
            return null;
        }

        try
        {
            var command = owner.GetEntryCommands().FirstOrDefault(contribution =>
                StringComparer.OrdinalIgnoreCase.Equals(contribution.CommandId, commandId));
            return command is null ? null : GuardApplicability(command, owner.GetType());
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(owner.GetType(), "catalog", exception);
            return null;
        }
    }

    /// <summary>Runs a registered entry command only on its owning capability.</summary>
    public Task<bool> ExecuteOwnedEntryCommandAsync(ICatalogFeaturePluginCapability owner, string commandId,
        IReadOnlyList<CatalogItem> entries, CancellationToken cancellationToken = default) =>
        _capabilities.Contains(owner, ReferenceEqualityComparer.Instance)
            ? ExecuteEntryCommandAsync([owner], commandId, entries, cancellationToken)
            : Task.FromResult(false);

    private static async Task<bool> ExecuteEntryCommandAsync(
        IReadOnlyList<ICatalogFeaturePluginCapability> capabilities, string commandId, IReadOnlyList<CatalogItem> entries,
        CancellationToken cancellationToken)
    {
        foreach (var capability in capabilities)
        {
            try
            {
                var command = capability.GetEntryCommands().FirstOrDefault(contribution =>
                    contribution.CommandId.Equals(commandId, StringComparison.OrdinalIgnoreCase));
                if (command is not null)
                {
                    return CanExecute(command, entries)
                        && await capability.ExecuteEntryCommandAsync(commandId, entries, cancellationToken)
                            .ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(capability.GetType(), "catalog", exception);
            }
        }

        return false;
    }

    private IReadOnlyList<T> Aggregate<T>(
        Func<ICatalogFeaturePluginCapability, IReadOnlyList<T>> selector,
        Func<T, string> keySelector,
        Func<T, int> orderSelector)
    {
        var results = new List<T>();
        foreach (var capability in _capabilities)
        {
            try
            {
                results.AddRange(selector(capability));
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(capability.GetType(), "catalog", exception);
            }
        }

        return results
            .DistinctBy(keySelector, StringComparer.OrdinalIgnoreCase)
            .OrderBy(orderSelector)
            .ToList();
    }

    private void OnCapabilityDataChanged(object? sender, EventArgs e) => DataChanged?.Invoke(this, EventArgs.Empty);

    private void OnCapabilityDetailsTabRequested(object? sender, EntryDetailsTabRequestEventArgs e) =>
        DetailsTabRequested?.Invoke(sender, e);
}

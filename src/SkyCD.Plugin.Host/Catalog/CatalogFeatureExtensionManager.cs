using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Plugins;
using SkyCD.Plugin.Host.Menu;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Toolbars;
using SkyCD.SDK.Models;

namespace SkyCD.Plugin.Host.Catalog;

/// <summary>
/// Host facade that aggregates catalog feature contributions (decorations, details columns, advanced-search
/// fields, toolbars and per-entry Properties tabs) from every enabled feature plugin and isolates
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
    public IReadOnlyList<AppliedCatalogItemDecoration> GetDecorations(IReadOnlyList<CatalogItem> entries)
    {
        var decorations = new List<AppliedCatalogItemDecoration>();
        foreach (var capability in _capabilities)
        {
            try
            {
                var contributions = capability.CatalogItemDecorations;
                foreach (var entry in entries)
                {
                    foreach (var contribution in contributions)
                    {
                        if (contribution.IsSupported(entry))
                        {
                            decorations.Add(new AppliedCatalogItemDecoration(entry.Id, contribution.BadgeText,
                                contribution.BadgeIcon, contribution.Tooltip, contribution.Attention));
                        }
                    }
                }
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
        static capability => capability.DetailsColumns,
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
                fields.AddRange(capability.AdvancedSearchFields);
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

    public IReadOnlyList<ToolbarContribution> GetToolbars(MenuExtensionManager menus) => Aggregate(
        owner => owner.Toolbars.Select(toolbar => toolbar with
        {
            Buttons = toolbar.Buttons.Where(button =>
                ReferenceEquals(menus.GetCommandOwner(button.CommandId), owner)
                && menus.GetContextMenuContribution(button.CommandId) is not null).ToArray()
        }).ToArray(),
        static toolbar => toolbar.Id,
        static toolbar => toolbar.Order);

    /// <summary>Gets every contributed Properties tab for the entry, de-duplicated by key and ordered.</summary>
    public IReadOnlyList<EntryDetailsTabContribution> GetEntryDetailsTabs(CatalogItem entry) => Aggregate(
        capability => capability.GetEntryDetailsTabs(entry),
        static tab => tab.Key,
        static tab => tab.Order);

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

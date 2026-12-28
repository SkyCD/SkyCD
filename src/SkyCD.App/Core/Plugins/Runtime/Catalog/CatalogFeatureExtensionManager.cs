using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.Plugin.Host.Menu;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.UI.Catalog.Columns;
using SkyCD.SDK.UI.Catalog.Decorations;
using SkyCD.SDK.UI.Catalog.PropertiesTabs;
using SkyCD.SDK.UI.Toolbars;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.Plugin.Host.Catalog;

/// <summary>
/// Host facade that aggregates catalog feature contributions (decorations, details columns, advanced-search
/// fields, toolbars and per-entry Properties tabs) from every enabled feature plugin and isolates
/// a failing plugin from the rest. It is domain-neutral: no specific feature is referenced.
/// </summary>
public sealed class CatalogFeatureExtensionManager
{
    private readonly IReadOnlyList<IPluginCapability> _capabilities;
    private readonly ILogger<CatalogFeatureExtensionManager>? logger;
    private readonly Func<IToolbarCapability, Exception, string?>? translateException;

    /// <summary>Raised when a contributing plugin asks the host to open one of its entry details tabs.</summary>
    public event EventHandler<EntryDetailsTabRequestEventArgs>? DetailsTabRequested;

    public CatalogFeatureExtensionManager(IEnumerable<IPluginCapability> catalogFeatureCapabilities,
        ILogger<CatalogFeatureExtensionManager>? logger = null, Func<IToolbarCapability, Exception, string?>? translateException = null)
    {
        this.logger = logger;
        this.translateException = translateException;
        _capabilities = catalogFeatureCapabilities.Distinct<IPluginCapability>(ReferenceEqualityComparer.Instance).ToList();
        foreach (var capability in _capabilities.OfType<IPropertiesTabsCapability>())
        {
            capability.DetailsTabRequested += OnCapabilityDetailsTabRequested;
        }
    }

    /// <summary>Computes decorations across all plugins for the given entries, in one pass per plugin.</summary>
    public IReadOnlyList<AppliedCatalogItemDecoration> GetDecorations(IReadOnlyList<CatalogItem> entries)
    {
        var decorations = new List<AppliedCatalogItemDecoration>();
        foreach (var capability in _capabilities.OfType<ICatalogItemDecorationsCapability>())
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

    /// <summary>Gets every contributed column and search-only field, de-duplicated by key and ordered.</summary>
    public IReadOnlyList<IDetailsColumn> GetDetailsColumns() => Aggregate<IDetailsColumnsCapability, IDetailsColumn>(
        static capability => capability.DetailsColumns,
        static column => column.Key,
        static column => column.Order);

    public IReadOnlyList<RegisteredToolbar> GetToolbars()
    {
        var toolbars = Aggregate<IToolbarCapability, RegisteredToolbar>(
            owner => owner.Toolbars.Select(toolbar => new RegisteredToolbar(owner, toolbar.Id, toolbar.Title,
                toolbar.Order, toolbar.Buttons.Select(button => new RegisteredToolbarButton(button))
                    .Where(button => !string.IsNullOrWhiteSpace(button.CommandId) && button.Icon is { Length: > 0 })
                    .DistinctBy(button => button.CommandId, StringComparer.OrdinalIgnoreCase).ToArray())).ToArray(),
            static toolbar => toolbar.Id, static toolbar => toolbar.Order);
        var admitted = toolbars.SelectMany(toolbar => toolbar.Buttons.Select(button => (toolbar.Owner, button.CommandId)))
            .GroupBy(binding => binding.CommandId, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.All(binding => ReferenceEquals(binding.Owner, group.First().Owner)))
            .Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return toolbars.Select(toolbar => toolbar with
        {
            Buttons = toolbar.Buttons.Where(button => admitted.Contains(button.CommandId)).ToArray()
        }).ToArray();
    }

    internal bool IsToolbarButtonChecked(RegisteredToolbar toolbar, IToolbarButton button)
    {
        try
        {
            return button is RegisteredToolbarButton { IsChecked: true };
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(toolbar.Owner.GetType(), "toolbar", exception);
            return false;
        }
    }

    public async Task<bool> IsToolbarButtonEnabledAsync(RegisteredToolbar toolbar, IToolbarButton button,
        ICatalog catalog, IReadOnlyCollection<CatalogItem> selection)
    {
        try
        {
            return await button.IsEnabledAsync(catalog, selection);
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(toolbar.Owner.GetType(), "toolbar", exception);
            return false;
        }
    }

    public async Task<bool> IsToolbarButtonVisibleAsync(RegisteredToolbar toolbar, IToolbarButton button,
        ICatalog catalog, IReadOnlyCollection<CatalogItem> selection)
    {
        try
        {
            return await button.IsVisibleAsync(catalog, selection);
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(toolbar.Owner.GetType(), "toolbar", exception);
            return false;
        }
    }

    public Task<MenuCommandExecutionResult> ExecuteToolbarButtonAsync(RegisteredToolbar toolbar, IToolbarButton button,
        ICatalog catalog, IReadOnlyCollection<CatalogItem> selection, TimeSpan timeout,
        CancellationToken cancellationToken = default, Func<bool>? isTimeoutSuspended = null) =>
        PluginCommandExecutor.ExecuteAsync(toolbar.Owner, button.CommandId, "toolbar",
            token => button.ExecuteAsync(catalog, selection, token), timeout, cancellationToken, isTimeoutSuspended,
            logger, exception => translateException?.Invoke(toolbar.Owner, exception));

    /// <summary>Gets every contributed Properties tab for the entry, de-duplicated by key and ordered.</summary>
    public IReadOnlyList<ICatalogItemPropertiesTab> GetEntryDetailsTabs(CatalogItem entry,
        Func<IPropertiesTabsCapability, CatalogItem>? bindEntry = null) => Aggregate<IPropertiesTabsCapability, ICatalogItemPropertiesTab>(
        capability => capability.GetEntryDetailsTabs(bindEntry?.Invoke(capability) ?? entry),
        static tab => tab.Key,
        static tab => tab.Order);

    private IReadOnlyList<T> Aggregate<TCapability, T>(
        Func<TCapability, IReadOnlyList<T>> selector,
        Func<T, string> keySelector,
        Func<T, int> orderSelector) where TCapability : IPluginCapability
    {
        var results = new List<(T Contribution, int Order)>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var capability in _capabilities.OfType<TCapability>())
        {
            try
            {
                foreach (var contribution in selector(capability))
                {
                    try
                    {
                        var key = keySelector(contribution);
                        ArgumentException.ThrowIfNullOrWhiteSpace(key);
                        if (keys.Contains(key)) continue;
                        var order = orderSelector(contribution);
                        keys.Add(key);
                        results.Add((contribution, order));
                    }
                    catch (Exception exception)
                    {
                        PluginFailure.Publish(capability.GetType(), "catalog", exception);
                    }
                }
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(capability.GetType(), "catalog", exception);
            }
        }

        return results
            .OrderBy(result => result.Order)
            .Select(result => result.Contribution)
            .ToList();
    }

    private void OnCapabilityDetailsTabRequested(object? sender, EntryDetailsTabRequestEventArgs e) =>
        DetailsTabRequested?.Invoke(sender, e);
}

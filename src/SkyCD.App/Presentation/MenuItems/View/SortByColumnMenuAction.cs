using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class SortByColumnMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.sort-by-column", string.Empty, "View.Arrange", localizer), IContextualMenuItem
{
    private DetailsColumnDefinition? column;
    private bool isChecked;

    public override bool CanExecuteInMenu => column is not null;
    public override string CommandId => column is { } definition ? $"skycd.sort-by-column.{definition.Id}" : base.CommandId;
    public override string? Description => MainWindowViewModel.DescribeSortCriterion(column?.Id, MnemonicText.Strip(Title), Localizer);
    public override object? DisplayIcon => isChecked ? '✓' : '\u00A0';
    public override string? Key => column is { } definition ? "sort_" + definition.Id : null;
    public override object? Parameter => column?.Id;
    public override string Title => column is { } definition
        ? Localizer.Get(definition.MenuHeaderKey ?? definition.HeaderKey)
        : string.Empty;

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (column is { } definition)
        {
            Apply(catalogViewModel, definition.Id, toggleDirection: false, Localizer);
        }

        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal static void Apply(MainWindowViewModel catalogViewModel, string? columnId, bool toggleDirection,
        ILocalizationService localizer)
    {
        var selected = catalogViewModel.GetSelectedBrowserItems();
        var mode = MainWindowViewModel.NormalizeSortMode(columnId);
        if (catalogViewModel.IsSortMode(mode))
        {
            catalogViewModel.CurrentSortMode = mode;
            if (toggleDirection)
            {
                catalogViewModel.IsSortDescending = !catalogViewModel.IsSortDescending;
            }
        }
        else
        {
            catalogViewModel.CurrentSortMode = mode;
            catalogViewModel.IsSortDescending = false;
        }

        catalogViewModel.RefreshBrowserItemsForSelection(selectionToRestore: selected);
        catalogViewModel.ShowTransientStatus(localizer.Format(TextKeys.ArrangeIconsBy, MainWindowViewModel.GetSortColumnLabel(mode)));
    }

    internal SortByColumnMenuAction ForColumn(DetailsColumnDefinition definition, bool selected)
    {
        column = definition;
        isChecked = selected;
        return this;
    }
}

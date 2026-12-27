using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class SortByColumnMenuAction(ILocalizationService localizer, MainWindowViewModel window, DetailsColumnDefinition column, bool isChecked)
    : BuiltInMenuItem($"skycd.sort-by-column.{column.Id}", string.Empty, localizer)
{
    public override string? Description => MainWindowViewModel.DescribeSortCriterion(column.Id, MnemonicText.Strip(Title), Localizer);
    public override string Title => Localizer.Get(column.MenuHeaderKey ?? column.HeaderKey);
    public override string? Key => "sort_" + column.Id;
    public override object? Parameter => column.Id;
    public override object? DisplayIcon => isChecked ? '✓' : '\u00A0';

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Apply(window, column.Id, toggleDirection: false, Localizer);
        return Task.CompletedTask;
    }
    internal static void Apply(MainWindowViewModel window, string? columnId, bool toggleDirection,
        ILocalizationService localizer)
    {
        var selected = window.GetSelectedBrowserItems();
        var mode = MainWindowViewModel.NormalizeSortMode(columnId);
        if (window.IsSortMode(mode))
        {
            window.CurrentSortMode = mode;
            if (toggleDirection)
            {
                window.IsSortDescending = !window.IsSortDescending;
            }
        }
        else
        {
            window.CurrentSortMode = mode;
            window.IsSortDescending = false;
        }

        window.RefreshBrowserItemsForSelection(selectionToRestore: selected);
        window.ShowTransientStatus(localizer.Format(TextKeys.ArrangeIconsBy, MainWindowViewModel.GetSortColumnLabel(mode)));
    }
}

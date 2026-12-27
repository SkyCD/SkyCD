using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class SortByColumnMenuAction(MainWindowViewModel window, string columnId, string title, bool isChecked)
    : BuiltInMenuItem($"skycd.sort-by-column.{columnId}", string.Empty)
{
    public override ICommand Command => window.SetSortModeCommand;
    public override string Title => title;
    public override string? Key => "sort_" + columnId;
    public override object? Parameter => columnId;
    public override object? DisplayIcon => isChecked ? '✓' : '\u00A0';

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.SetSortModeCommand.CanExecute(columnId));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.SetSortModeCommand.CanExecute(columnId))
        {
            window.SetSortModeCommand.Execute(columnId);
        }

        return Task.CompletedTask;
    }
}

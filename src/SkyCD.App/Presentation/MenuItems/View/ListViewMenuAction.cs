using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class ListViewMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.list-view", TextKeys.List)
{
    public override ICommand Command => window.SetViewModeCommand;
    public override string? Key => "view_list";
    public override object? Parameter => "List";
    public override object? DisplayIcon => window.IsListViewChecked ? '✓' : '\u00A0';

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.SetViewModeCommand.CanExecute("List"));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.SetViewModeCommand.CanExecute("List"))
        {
            window.SetViewModeCommand.Execute("List");
        }

        return Task.CompletedTask;
    }
}

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class CollapseMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.collapse", TextKeys.Collapse)
{
    public override ICommand Command => window.CollapseSelectionCommand;
    public override object? Parameter => "tree";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.CollapseSelectionCommand.CanExecute("tree"));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.CollapseSelectionCommand.CanExecute("tree"))
        {
            window.CollapseSelectionCommand.Execute("tree");
        }

        return Task.CompletedTask;
    }
}

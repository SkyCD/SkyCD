using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class ExpandMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.expand", TextKeys.Expand)
{
    public override ICommand Command => window.ExpandSelectionCommand;
    public override object? Parameter => "tree";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.ExpandSelectionCommand.CanExecute("tree"));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.ExpandSelectionCommand.CanExecute("tree"))
        {
            window.ExpandSelectionCommand.Execute("tree");
        }

        return Task.CompletedTask;
    }
}

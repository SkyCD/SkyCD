using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class CutMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.cut", TextKeys.CutMenu)
{
    public override ICommand Command => window.CutCommand;
    public override string? InputGesture => "Ctrl+X";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.CutCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.CutCommand.CanExecute(null))
        {
            window.CutCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}

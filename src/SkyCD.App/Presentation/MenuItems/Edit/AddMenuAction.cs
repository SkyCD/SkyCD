using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class AddMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.add", TextKeys.Add)
{
    public override ICommand Command => window.AddItemCommand;
    public override string? InputGesture => "F2";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.AddItemCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.AddItemCommand.CanExecute(null))
        {
            window.AddItemCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}

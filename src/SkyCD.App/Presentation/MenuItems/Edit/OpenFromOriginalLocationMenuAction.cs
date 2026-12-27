using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class OpenFromOriginalLocationMenuAction(MainWindowViewModel window, ActivePane pane)
    : BuiltInMenuItem("skycd.open-from-original-location", AppUiKeys.OpenFromOriginalLocation)
{
    public override ICommand Command => window.OpenFromOriginalLocationCommand;
    public override string? Key => "open_from_original_location";
    public override object? Parameter => pane;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.OpenFromOriginalLocationCommand.CanExecute(pane));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.OpenFromOriginalLocationCommand.CanExecute(pane))
        {
            window.OpenFromOriginalLocationCommand.Execute(pane);
        }

        return Task.CompletedTask;
    }
}

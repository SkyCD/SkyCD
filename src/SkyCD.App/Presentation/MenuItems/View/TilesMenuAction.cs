using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class TilesMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.tiles", TextKeys.Tiles)
{
    public override ICommand Command => window.SetViewModeCommand;
    public override string? Key => "view_tiles";
    public override object? Parameter => "Tiles";
    public override object? DisplayIcon => window.IsTilesViewChecked ? '✓' : '\u00A0';

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.SetViewModeCommand.CanExecute("Tiles"));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.SetViewModeCommand.CanExecute("Tiles"))
        {
            window.SetViewModeCommand.Execute("Tiles");
        }

        return Task.CompletedTask;
    }
}

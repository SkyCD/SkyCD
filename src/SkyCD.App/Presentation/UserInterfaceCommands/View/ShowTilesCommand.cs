using SkyCD.Presentation.Icons;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.UI.Controls.Lists;
using SkyCD.Presentation.Menus.Items.View;

namespace SkyCD.Presentation.UserInterfaceCommands.View;

internal sealed class ShowTilesCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(ToolbarCommandIds.ViewTiles, TextKeys.Tiles, "View", localizer,
        AppUiKeys.ViewMenu, BuiltInToolbarArtwork.ViewTiles)
{
    public override string? Description => Localizer.Format("core.menu.commands.view_mode", MnemonicText.Strip(Title));
    public override object? DisplayIcon => catalogViewModel.IsTilesViewChecked ? '✓' : '\u00A0';
    public override string? Key => "view_tiles";
    public override object? Parameter => "Tiles";

    protected override bool ToolbarChecked => catalogViewModel.IsTilesViewChecked;
    protected override bool ToolbarToggle => true;

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ViewModeSelection.Apply(catalogViewModel, BrowserViewMode.Tiles, Localizer);
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);
}

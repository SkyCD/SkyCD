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

internal sealed class ShowSmallIconsCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(ToolbarCommandIds.ViewSmallIcons, TextKeys.SmallIcons2, "View", localizer,
        AppUiKeys.ViewMenu, BuiltInToolbarArtwork.ViewSmallIcons)
{
    public override string? Description => Localizer.Format("core.menu.commands.view_mode", MnemonicText.Strip(Title));
    public override object? DisplayIcon => catalogViewModel.IsSmallIconsViewChecked ? '✓' : '\u00A0';
    public override string? Key => "view_small";
    public override object? Parameter => "SmallIcons";

    protected override bool ToolbarChecked => catalogViewModel.IsSmallIconsViewChecked;
    protected override bool ToolbarToggle => true;

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ViewModeSelection.Apply(catalogViewModel, BrowserViewMode.SmallIcons, Localizer);
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);
}

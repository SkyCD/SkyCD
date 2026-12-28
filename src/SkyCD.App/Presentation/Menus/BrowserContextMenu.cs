using System.Collections.Generic;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Menus.Items.Edit;
using SkyCD.Presentation.Menus.Items;
using SkyCD.Presentation.UserInterfaceCommands.Edit;
using SkyCD.Presentation.UserInterfaceCommands.View;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI.Menu;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Menus;

internal sealed class BrowserContextMenu(MainWindowViewModel catalogViewModel)
    : BuiltInMenuRoot("skycd.browser.context-menu", location: IBuiltInMenuItem.Browser)
{
    public override IReadOnlyCollection<IMenuItem> Submenus =>
    [
        new BuiltInMenuGroup("edit_status", LocalizationService.Current.Get(TextKeys.Status),
            LocalizationService.Current.Get("core.menu.commands.status_menu"), catalogViewModel.GetStatusMenuCommands()),
        MenuSeparator.Instance,
        new BuiltInMenuGroup("View", LocalizationService.Current.Get(TextKeys.View),
            LocalizationService.Current.Get("core.menu.commands.view_menu"),
            [
                catalogViewModel.ResolveMenuAction<ShowSmallIconsCommand>(),
                catalogViewModel.ResolveMenuAction<ShowLargeIconsCommand>(),
                catalogViewModel.ResolveMenuAction<ShowListViewCommand>(),
                catalogViewModel.ResolveMenuAction<ShowDetailsViewCommand>(),
                catalogViewModel.ResolveMenuAction<ShowTilesCommand>()
            ]),
        MenuSeparator.Instance,
        new BuiltInMenuGroup("Arrange", LocalizationService.Current.Get(TextKeys.ArrangeIconsBy2),
            LocalizationService.Current.Get("core.menu.commands.arrange_menu"), catalogViewModel.GetArrangeMenuCommands()),
        catalogViewModel.ResolveMenuAction<RefreshCatalogCommand>(),
        .. catalogViewModel.GetSourceMenuCommands(catalogViewModel.SelectedBrowserItem?.Id),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<OpenFromOriginalLocationMenuItem>().ForPane(ActivePane.Browser),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<AddCatalogItemCommand>(),
        catalogViewModel.ResolveMenuAction<RenameCatalogItemCommand>().ForPane(ActivePane.Browser),
        catalogViewModel.ResolveMenuAction<DeleteCatalogItemsCommand>().AtPlacement(DeleteCatalogItemsCommand.Placement.Browser),
        MenuSeparator.Instance,
        .. catalogViewModel.GetRootContextMenuContributions(),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<ShowItemPropertiesCommand>()
    ];
}

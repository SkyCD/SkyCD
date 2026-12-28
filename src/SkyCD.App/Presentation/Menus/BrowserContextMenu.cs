using System.Collections.Generic;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.Edit;
using SkyCD.Presentation.MenuItems;
using SkyCD.Presentation.UserInterfaceCommands.Edit;
using SkyCD.Presentation.UserInterfaceCommands.View;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using static SkyCD.Presentation.MenuItems.MenuItemPresentation;

namespace SkyCD.Presentation.Menus;

internal sealed class BrowserContextMenu(MainWindowViewModel catalogViewModel) : ICatalogContextMenu
{
    public IReadOnlyList<MainMenuItemViewModel> Build()
    {
        return NormalizeMenuSeparators(
        [
            new MainMenuItemViewModel
            {
                Key = "edit_status",
                Header = LocalizationService.Current.Get(TextKeys.Status),
                Description = LocalizationService.Current.Get("core.menu.commands.status_menu"),
                Items = catalogViewModel.BuildStatusMenuItems()
            },
            Separator(),
            new MainMenuItemViewModel
            {
                Key = "View",
                Header = LocalizationService.Current.Get(TextKeys.View),
                Description = LocalizationService.Current.Get("core.menu.commands.view_menu"),
                Items =
                [
                    catalogViewModel.ResolveMenuAction<ShowSmallIconsCommand>().ToMenuItem(catalogViewModel),
                    catalogViewModel.ResolveMenuAction<ShowLargeIconsCommand>().ToMenuItem(catalogViewModel),
                    catalogViewModel.ResolveMenuAction<ShowListViewCommand>().ToMenuItem(catalogViewModel),
                    catalogViewModel.ResolveMenuAction<ShowDetailsViewCommand>().ToMenuItem(catalogViewModel),
                    catalogViewModel.ResolveMenuAction<ShowTilesCommand>().ToMenuItem(catalogViewModel)
                ]
            },
            Separator(),
            new MainMenuItemViewModel
            {
                Key = "Arrange",
                Header = LocalizationService.Current.Get(TextKeys.ArrangeIconsBy2),
                Description = LocalizationService.Current.Get("core.menu.commands.arrange_menu"),
                Items = catalogViewModel.BuildArrangeByMenuItems()
            },
            catalogViewModel.ResolveMenuAction<RefreshCatalogCommand>().ToMenuItem(catalogViewModel),
            ..catalogViewModel.BuildSourceMenu(catalogViewModel.SelectedBrowserItem?.Id),
            Separator(),
            catalogViewModel.ResolveMenuAction<OpenFromOriginalLocationMenuItem>().ForPane(ActivePane.Browser).ToMenuItem(catalogViewModel),
            Separator(),
            catalogViewModel.ResolveMenuAction<AddCatalogItemCommand>().ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<RenameCatalogItemCommand>().ForPane(ActivePane.Browser).ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<DeleteCatalogItemsCommand>().AtPlacement(DeleteCatalogItemsCommand.Placement.Browser).ToMenuItem(catalogViewModel),
            Separator(),
            ..catalogViewModel.BuildFeatureMenuGroups(),
            Separator(),
            catalogViewModel.ResolveMenuAction<ShowItemPropertiesCommand>().ToMenuItem(catalogViewModel)
        ]);
    }
}

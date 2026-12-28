using System.Collections.Generic;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.Edit;
using SkyCD.Presentation.MenuItems.View;
using SkyCD.Presentation.MenuItems;
using SkyCD.Presentation.UserInterfaceCommands.Edit;
using SkyCD.Presentation.UserInterfaceCommands.View;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using static SkyCD.Presentation.MenuItems.MenuItemPresentation;

namespace SkyCD.Presentation.Menus;

internal sealed class TreeContextMenu(MainWindowViewModel catalogViewModel) : ICatalogContextMenu
{
    public IReadOnlyList<MainMenuItemViewModel> Build()
    {
        return NormalizeMenuSeparators(
        [
            .. BuildTreeExpansionMenuItems(),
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
            ..catalogViewModel.BuildSourceMenu(catalogViewModel.SelectedTreeNode?.Key),
            Separator(),
            catalogViewModel.ResolveMenuAction<OpenFromOriginalLocationMenuItem>().ForPane(ActivePane.Tree).ToMenuItem(catalogViewModel),
            Separator(),
            catalogViewModel.ResolveMenuAction<AddCatalogItemCommand>().ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<RenameCatalogItemCommand>().ForPane(ActivePane.Tree).ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<DeleteCatalogItemsCommand>().AtPlacement(DeleteCatalogItemsCommand.Placement.Tree).ToMenuItem(catalogViewModel),
            Separator(),
            catalogViewModel.ResolveMenuAction<CopyCatalogItemsCommand>().ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<PasteCatalogItemsCommand>().ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<CutCatalogItemsCommand>().ToMenuItem(catalogViewModel),
            Separator(),
            ..catalogViewModel.BuildFeatureMenuGroups(),
            Separator(),
            catalogViewModel.ResolveMenuAction<ShowItemPropertiesCommand>().ToMenuItem(catalogViewModel)
        ]);
    }

    private IReadOnlyList<MainMenuItemViewModel> BuildTreeExpansionMenuItems() =>
        catalogViewModel.SelectedTreeNode is { Children.Count: > 0 }
            ?
            [
                catalogViewModel.ResolveMenuAction<ExpandFolderMenuItem>().ToMenuItem(catalogViewModel),
                catalogViewModel.ResolveMenuAction<CollapseFolderMenuItem>().ToMenuItem(catalogViewModel),
                Separator()
            ]
            : [];
}

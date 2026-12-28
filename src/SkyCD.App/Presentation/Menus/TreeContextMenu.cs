using System.Collections.Generic;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Menus.Items.Edit;
using SkyCD.Presentation.Menus.Items.View;
using SkyCD.Presentation.Menus.Items;
using SkyCD.Presentation.UserInterfaceCommands.Edit;
using SkyCD.Presentation.UserInterfaceCommands.View;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI.Menu;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Menus;

internal sealed class TreeContextMenu(MainWindowViewModel catalogViewModel)
    : BuiltInMenuRoot("skycd.tree.context-menu", location: IBuiltInMenuItem.Tree)
{
    public override IReadOnlyCollection<IMenuItem> Submenus =>
    [
        .. BuildExpansionItems(),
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
        .. catalogViewModel.GetSourceMenuCommands(catalogViewModel.SelectedTreeNode?.Key),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<OpenFromOriginalLocationMenuItem>().ForPane(ActivePane.Tree),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<AddCatalogItemCommand>(),
        catalogViewModel.ResolveMenuAction<RenameCatalogItemCommand>().ForPane(ActivePane.Tree),
        catalogViewModel.ResolveMenuAction<DeleteCatalogItemsCommand>().AtPlacement(DeleteCatalogItemsCommand.Placement.Tree),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<CopyCatalogItemsCommand>(),
        catalogViewModel.ResolveMenuAction<PasteCatalogItemsCommand>(),
        catalogViewModel.ResolveMenuAction<CutCatalogItemsCommand>(),
        MenuSeparator.Instance,
        .. catalogViewModel.GetRootContextMenuContributions(),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<ShowItemPropertiesCommand>()
    ];

    private IReadOnlyCollection<IMenuItem> BuildExpansionItems() =>
        catalogViewModel.SelectedTreeNode is { Children.Count: > 0 }
            ?
            [
                catalogViewModel.ResolveMenuAction<ExpandFolderMenuItem>(),
                catalogViewModel.ResolveMenuAction<CollapseFolderMenuItem>(),
                MenuSeparator.Instance
            ]
            : [];
}

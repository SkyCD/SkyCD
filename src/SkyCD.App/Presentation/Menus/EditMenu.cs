using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems;
using SkyCD.Presentation.UserInterfaceCommands.Edit;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using static SkyCD.Presentation.MenuItems.MenuItemPresentation;

namespace SkyCD.Presentation.Menus;

internal sealed class EditMenu(MainWindowViewModel catalogViewModel) : ITopLevelMenu
{
    internal const string SearchLocation = "Edit.Search";

    public int Order => 1;

    public MainMenuItemViewModel Build() => new()
    {
        Key = "Edit",
        Header = LocalizationService.Current.Get(AppUiKeys.EditMenu),
        Description = LocalizationService.Current.Get("core.menu.commands.edit_menu"),
        Items =
        [
            catalogViewModel.ResolveMenuAction<UndoCommand>().ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<RedoCommand>().ToMenuItem(catalogViewModel),
            Separator(),
            catalogViewModel.ResolveMenuAction<AddCatalogItemCommand>().ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<DeleteCatalogItemsCommand>().AtPlacement(DeleteCatalogItemsCommand.Placement.Edit).ToMenuItem(catalogViewModel),
            new MainMenuItemViewModel
            {
                Key = "edit_status",
                Header = LocalizationService.Current.Get(TextKeys.Status),
                Description = LocalizationService.Current.Get("core.menu.commands.status_menu"),
                IsEnabled = catalogViewModel.IsDeleteEnabled,
                Items = catalogViewModel.BuildStatusMenuItems()
            },
            Separator(),
            catalogViewModel.ResolveMenuAction<FindCatalogItemsCommand>().ToMenuItem(catalogViewModel),
            ..catalogViewModel.BuildPluginMenuItems(SearchLocation),
            Separator(),
            catalogViewModel.ResolveMenuAction<ShowItemPropertiesCommand>().InMainMenu().ToMenuItem(catalogViewModel)
        ]
    };
}

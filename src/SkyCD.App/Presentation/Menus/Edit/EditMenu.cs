using System.Collections.Generic;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.UserInterfaceCommands.Edit;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI.Menu;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Menus.Edit;

internal sealed class EditMenu(MainWindowViewModel catalogViewModel)
    : BuiltInMenuRoot("Edit", AppUiKeys.EditMenu, "core.menu.commands.edit_menu", 1)
{
    internal const string SearchLocation = "Edit.Search";

    public override IReadOnlyCollection<IMenuItem> Submenus =>
    [
        catalogViewModel.ResolveMenuAction<UndoCommand>(),
        catalogViewModel.ResolveMenuAction<RedoCommand>(),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<AddCatalogItemCommand>(),
        catalogViewModel.ResolveMenuAction<DeleteCatalogItemsCommand>().AtPlacement(DeleteCatalogItemsCommand.Placement.Edit),
        new BuiltInMenuGroup("edit_status", LocalizationService.Current.Get(TextKeys.Status),
            LocalizationService.Current.Get("core.menu.commands.status_menu"),
            catalogViewModel.GetStatusMenuCommands(), catalogViewModel.IsDeleteEnabled),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<FindCatalogItemsCommand>(),
        .. catalogViewModel.GetPluginMenuContributions(SearchLocation),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<ShowItemPropertiesCommand>().InMainMenu()
    ];
}

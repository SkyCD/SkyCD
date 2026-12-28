using System.Collections.Generic;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.File;
using SkyCD.Presentation.MenuItems;
using SkyCD.Presentation.UserInterfaceCommands.File;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using static SkyCD.Presentation.MenuItems.MenuItemPresentation;

namespace SkyCD.Presentation.Menus;

internal sealed class FileMenu(MainWindowViewModel catalogViewModel) : ITopLevelMenu
{
    public int Order => 0;

    public MainMenuItemViewModel Build() => new()
    {
        Key = "File",
        Header = LocalizationService.Current.Get(AppUiKeys.FileMenu),
        Description = LocalizationService.Current.Get("core.menu.commands.file_menu"),
        Items =
        [
            catalogViewModel.ResolveMenuAction<NewCatalogCommand>().ToMenuItem(catalogViewModel),
            Separator(),
            catalogViewModel.ResolveMenuAction<OpenCatalogCommand>().ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<SaveCatalogCommand>().ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<SaveCatalogAsCommand>().ToMenuItem(catalogViewModel),
            Separator(),
            catalogViewModel.ResolveMenuAction<ExportCatalogCommand>().ToMenuItem(catalogViewModel),
            ..BuildPluginItems(),
            Separator(),
            catalogViewModel.ResolveMenuAction<ExitMenuItem>().ToMenuItem(catalogViewModel)
        ]
    };

    private IReadOnlyList<MainMenuItemViewModel> BuildPluginItems()
    {
        var items = catalogViewModel.BuildPluginMenuItems("File", fileMenu: true);
        return items.Count == 0 ? [] : [Separator(), .. items];
    }
}

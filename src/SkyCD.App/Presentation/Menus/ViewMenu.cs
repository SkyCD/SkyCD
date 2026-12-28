using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems;
using SkyCD.Presentation.UserInterfaceCommands.View;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using static SkyCD.Presentation.MenuItems.MenuItemPresentation;

namespace SkyCD.Presentation.Menus;

internal sealed class ViewMenu(MainWindowViewModel catalogViewModel) : ITopLevelMenu
{
    public int Order => 2;

    public MainMenuItemViewModel Build() => new()
    {
        Key = "View",
        Header = LocalizationService.Current.Get(AppUiKeys.ViewMenu),
        Description = LocalizationService.Current.Get("core.menu.commands.view_menu"),
        Items =
        [
            new MainMenuItemViewModel
            {
                Key = "view_toolbars",
                Header = LocalizationService.Current.Get(AppUiKeys.Toolbars),
                Description = LocalizationService.Current.Get("core.menu.commands.toolbars_menu"),
                Items = catalogViewModel.BuildToolbarMenuItems()
            },
            catalogViewModel.ResolveMenuAction<ToggleStatusBarCommand>().ToMenuItem(catalogViewModel),
            Separator(),
            catalogViewModel.ResolveMenuAction<ShowTilesCommand>().ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<ShowSmallIconsCommand>().ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<ShowLargeIconsCommand>().ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<ShowListViewCommand>().ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<ShowDetailsViewCommand>().ToMenuItem(catalogViewModel),
            Separator(),
            new MainMenuItemViewModel
            {
                Header = LocalizationService.Current.Get(TextKeys.ArrangeIconsBy2),
                Description = LocalizationService.Current.Get("core.menu.commands.arrange_menu"),
                Items = catalogViewModel.BuildArrangeByMenuItems()
            },
            catalogViewModel.ResolveMenuAction<RefreshCatalogCommand>().InMainMenu().ToMenuItem(catalogViewModel)
        ]
    };
}

using System.Collections.Generic;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.UserInterfaceCommands.View;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI.Menu;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Menus.View;

internal sealed class ViewMenu(MainWindowViewModel catalogViewModel)
    : BuiltInMenuRoot("View", AppUiKeys.ViewMenu, "core.menu.commands.view_menu", 2)
{
    public override IReadOnlyCollection<IMenuItem> Submenus =>
    [
        new BuiltInMenuGroup("view_toolbars", LocalizationService.Current.Get(AppUiKeys.Toolbars),
            LocalizationService.Current.Get("core.menu.commands.toolbars_menu"), catalogViewModel.GetToolbarMenuCommands()),
        catalogViewModel.ResolveMenuAction<ToggleStatusBarCommand>(),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<ShowTilesCommand>(),
        catalogViewModel.ResolveMenuAction<ShowSmallIconsCommand>(),
        catalogViewModel.ResolveMenuAction<ShowLargeIconsCommand>(),
        catalogViewModel.ResolveMenuAction<ShowListViewCommand>(),
        catalogViewModel.ResolveMenuAction<ShowDetailsViewCommand>(),
        MenuSeparator.Instance,
        new BuiltInMenuGroup(string.Empty, LocalizationService.Current.Get(TextKeys.ArrangeIconsBy2),
            LocalizationService.Current.Get("core.menu.commands.arrange_menu"), catalogViewModel.GetArrangeMenuCommands()),
        catalogViewModel.ResolveMenuAction<RefreshCatalogCommand>().InMainMenu()
    ];
}

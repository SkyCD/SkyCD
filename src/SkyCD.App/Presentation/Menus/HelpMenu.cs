using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.Help;
using SkyCD.Presentation.MenuItems;
using SkyCD.Presentation.UserInterfaceCommands.Help;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using static SkyCD.Presentation.MenuItems.MenuItemPresentation;

namespace SkyCD.Presentation.Menus;

internal sealed class HelpMenu(MainWindowViewModel catalogViewModel) : ITopLevelMenu
{
    public int Order => 4;

    public MainMenuItemViewModel Build() => new()
    {
        Key = "Help",
        Header = LocalizationService.Current.Get(AppUiKeys.HelpMenu),
        Description = LocalizationService.Current.Get("core.menu.commands.help_menu"),
        Items =
        [
            catalogViewModel.ResolveMenuAction<ProjectWebsiteMenuItem>().ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<GitHubProjectMenuItem>().ToMenuItem(catalogViewModel),
            Separator(),
            catalogViewModel.ResolveMenuAction<ShowAboutSkyCdCommand>().ToMenuItem(catalogViewModel)
        ]
    };
}

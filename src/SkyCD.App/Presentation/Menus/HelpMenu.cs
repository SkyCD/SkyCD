using System.Collections.Generic;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Menus.Items.Help;
using SkyCD.Presentation.UserInterfaceCommands.Help;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI.Menu;

namespace SkyCD.Presentation.Menus;

internal sealed class HelpMenu(MainWindowViewModel catalogViewModel)
    : BuiltInMenuRoot("Help", AppUiKeys.HelpMenu, "core.menu.commands.help_menu", 4)
{
    public override IReadOnlyCollection<IMenuItem> Submenus =>
    [
        catalogViewModel.ResolveMenuAction<ProjectWebsiteMenuItem>(),
        catalogViewModel.ResolveMenuAction<GitHubProjectMenuItem>(),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<ShowAboutSkyCdCommand>()
    ];
}

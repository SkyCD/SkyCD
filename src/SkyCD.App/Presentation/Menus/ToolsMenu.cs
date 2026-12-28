using System.Collections.Generic;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems;
using SkyCD.Presentation.UserInterfaceCommands.Tools;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using static SkyCD.Presentation.MenuItems.MenuItemPresentation;

namespace SkyCD.Presentation.Menus;

internal sealed class ToolsMenu(MainWindowViewModel catalogViewModel) : ITopLevelMenu
{
    public int Order => 3;

    public MainMenuItemViewModel Build() => new()
    {
        Key = "Tools",
        Header = LocalizationService.Current.Get(AppUiKeys.ToolsMenu),
        Description = LocalizationService.Current.Get("core.menu.commands.tools_menu"),
        Items = BuildItems()
    };

    private IReadOnlyList<MainMenuItemViewModel> BuildItems()
    {
        var contributions = catalogViewModel.BuildPluginMenuItems("Tools");
        var items = new List<MainMenuItemViewModel>
        {
            catalogViewModel.ResolveMenuAction<OpenOptionsCommand>().ToMenuItem(catalogViewModel),
            catalogViewModel.ResolveMenuAction<FillMissingDataCommand>().ToMenuItem(catalogViewModel)
        };
        if (contributions.Count > 0)
        {
            items.Add(Separator());
            items.AddRange(contributions);
        }

        return NormalizeMenuSeparators(items);
    }
}

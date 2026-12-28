using System.Collections.Generic;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.UserInterfaceCommands.Tools;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI.Menu;

namespace SkyCD.Presentation.Menus.Tools;

internal sealed class ToolsMenu(MainWindowViewModel catalogViewModel)
    : BuiltInMenuRoot("Tools", AppUiKeys.ToolsMenu, "core.menu.commands.tools_menu", 3)
{
    public override IReadOnlyCollection<IMenuItem> Submenus =>
    [
        catalogViewModel.ResolveMenuAction<OpenOptionsCommand>(),
        catalogViewModel.ResolveMenuAction<FillMissingDataCommand>(),
        .. BuildPluginItems()
    ];

    private IReadOnlyCollection<IMenuItem> BuildPluginItems()
    {
        var items = catalogViewModel.GetPluginMenuContributions(CommandId);
        return items.Count == 0 ? [] : [MenuSeparator.Instance, .. items];
    }
}

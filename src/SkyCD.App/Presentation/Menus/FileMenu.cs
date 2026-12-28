using System.Collections.Generic;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Menus.Items.File;
using SkyCD.Presentation.UserInterfaceCommands.File;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI.Menu;

namespace SkyCD.Presentation.Menus;

internal sealed class FileMenu(MainWindowViewModel catalogViewModel)
    : BuiltInMenuRoot("File", AppUiKeys.FileMenu, "core.menu.commands.file_menu", 0)
{
    public override IReadOnlyCollection<IMenuItem> Submenus =>
    [
        catalogViewModel.ResolveMenuAction<NewCatalogCommand>(),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<OpenCatalogCommand>(),
        catalogViewModel.ResolveMenuAction<SaveCatalogCommand>(),
        catalogViewModel.ResolveMenuAction<SaveCatalogAsCommand>(),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<ExportCatalogCommand>(),
        .. BuildPluginItems(),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<ExitMenuItem>()
    ];

    private IReadOnlyCollection<IMenuItem> BuildPluginItems()
    {
        var items = catalogViewModel.GetPluginMenuContributions(CommandId);
        return items.Count == 0 ? [] : [MenuSeparator.Instance, .. items];
    }
}

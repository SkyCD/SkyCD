using System.Collections.Generic;
using System.Linq;
using SkyCD.Presentation.UserInterfaceCommands.View;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI.Menu;

namespace SkyCD.Presentation.Menus.Context.DetailsHeader;

internal sealed class DetailsHeaderMenu(MainWindowViewModel catalogViewModel)
    : BuiltInMenuRoot("skycd.details-header.context-menu", location: "skycd.details-header")
{
    public override IReadOnlyCollection<IMenuItem> Submenus =>
    [
        ..DetailsColumnsCatalog.All.Select(definition => catalogViewModel.ResolveMenuAction<ToggleDetailsColumnVisibilityCommand>()
            .ForColumn(definition)),
        MenuSeparator.Instance,
        catalogViewModel.ResolveMenuAction<ConfigureDetailsColumnsCommand>()
    ];

    internal void Refresh(IReadOnlyList<MainMenuItemViewModel> items)
    {
        foreach (var item in items)
        {
            if (item.BuiltInItem is ConfigureDetailsColumnsCommand configure)
            {
                item.Header = configure.Title;
                continue;
            }

            var definition = DetailsColumnsCatalog.Find(item.CommandParameter as string);
            if (definition is null || item.BuiltInItem is not ToggleDetailsColumnVisibilityCommand column)
            {
                continue;
            }

            column.UpdatePresentation(item, definition,
                catalogViewModel.FindDetailsColumnSetting(definition.Id)?.IsVisible == true);
        }
    }
}

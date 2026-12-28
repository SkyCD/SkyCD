using System.Collections.Generic;
using System.Linq;
using SkyCD.Presentation.MenuItems;
using SkyCD.Presentation.UserInterfaceCommands.View;
using SkyCD.Presentation.ViewModels;
using static SkyCD.Presentation.MenuItems.MenuItemPresentation;

namespace SkyCD.Presentation.Menus;

internal sealed class DetailsHeaderMenu(MainWindowViewModel catalogViewModel) : ICatalogContextMenu
{
    public IReadOnlyList<MainMenuItemViewModel> Build() =>
    [
        ..DetailsColumnsCatalog.All.Select(definition => catalogViewModel.ResolveMenuAction<ToggleDetailsColumnVisibilityCommand>()
            .ForColumn(definition).ToMenuItem(catalogViewModel)),
        Separator(),
        catalogViewModel.ResolveMenuAction<ConfigureDetailsColumnsCommand>().ToMenuItem(catalogViewModel)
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

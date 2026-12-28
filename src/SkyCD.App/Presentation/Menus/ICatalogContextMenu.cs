using System.Collections.Generic;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.Presentation.Menus;

internal interface ICatalogContextMenu
{
    IReadOnlyList<MainMenuItemViewModel> Build();
}

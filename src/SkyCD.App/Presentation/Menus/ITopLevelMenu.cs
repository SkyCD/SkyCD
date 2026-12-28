using SkyCD.Presentation.ViewModels;

namespace SkyCD.Presentation.Menus;

internal interface ITopLevelMenu
{
    int Order { get; }

    MainMenuItemViewModel Build();
}

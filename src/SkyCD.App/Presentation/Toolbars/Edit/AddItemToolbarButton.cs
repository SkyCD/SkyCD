using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.Edit;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.Edit;

internal sealed class AddItemToolbarButton(ILocalizationService localizer, AddMenuAction action)
    : MenuToolbarButton(ToolbarCommandIds.AddItem, AppUiKeys.EditMenu, TextKeys.Add, BuiltInToolbarArtwork.AddItem, localizer, action)
{
}

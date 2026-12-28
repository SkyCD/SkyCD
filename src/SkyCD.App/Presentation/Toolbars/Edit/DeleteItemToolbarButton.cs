using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.Edit;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.Edit;

internal sealed class DeleteItemToolbarButton(ILocalizationService localizer, DeleteMenuAction action)
    : MenuToolbarButton(ToolbarCommandIds.DeleteItem, AppUiKeys.EditMenu, TextKeys.Delete, BuiltInToolbarArtwork.DeleteItem, localizer, action)
{
}

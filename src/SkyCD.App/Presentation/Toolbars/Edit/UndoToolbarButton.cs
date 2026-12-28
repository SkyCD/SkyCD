using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.Edit;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.Edit;

internal sealed class UndoToolbarButton(ILocalizationService localizer, UndoMenuAction action)
    : MenuToolbarButton(ToolbarCommandIds.Undo, AppUiKeys.EditMenu, TextKeys.Undo, BuiltInToolbarArtwork.Undo, localizer, action)
{
}

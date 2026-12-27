using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.Edit;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.Edit;

internal sealed class RedoToolbarButton(ILocalizationService localizer, RedoMenuAction action)
    : MenuToolbarButton(ToolbarCommandIds.Redo, AppUiKeys.EditMenu, TextKeys.Redo, BuiltInToolbarArtwork.Redo, localizer, action)
{
}

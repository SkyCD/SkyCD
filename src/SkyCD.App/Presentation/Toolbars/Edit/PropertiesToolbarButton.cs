using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.Edit;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.Edit;

internal sealed class PropertiesToolbarButton(ILocalizationService localizer, PropertiesMenuAction action)
    : MenuToolbarButton(ToolbarCommandIds.Properties, AppUiKeys.EditMenu, TextKeys.Properties, BuiltInToolbarArtwork.Properties, localizer, action)
{
}

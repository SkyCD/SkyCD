using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.Tools;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.Tools;

internal sealed class OptionsToolbarButton(ILocalizationService localizer, OptionsMenuAction action)
    : MenuToolbarButton(ToolbarCommandIds.Options, AppUiKeys.ToolsMenu, AppUiKeys.Options, BuiltInToolbarArtwork.Options, localizer, action)
{
}

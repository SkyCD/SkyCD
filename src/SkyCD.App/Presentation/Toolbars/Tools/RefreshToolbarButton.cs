using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.View;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.Tools;

internal sealed class RefreshToolbarButton(ILocalizationService localizer, RefreshMenuAction action)
    : MenuToolbarButton(ToolbarCommandIds.Refresh, AppUiKeys.ToolsMenu, TextKeys.Refresh, BuiltInToolbarArtwork.Refresh, localizer, action)
{
}

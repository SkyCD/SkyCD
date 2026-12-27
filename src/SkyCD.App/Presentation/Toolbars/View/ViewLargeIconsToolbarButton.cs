using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.View;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.View;

internal sealed class ViewLargeIconsToolbarButton(ILocalizationService localizer, LargeIconsMenuAction action, MainWindowViewModel catalogViewModel)
    : MenuToolbarButton(ToolbarCommandIds.ViewLargeIcons, AppUiKeys.ViewMenu, TextKeys.LargeIconsMenu, BuiltInToolbarArtwork.ViewLargeIcons, localizer, action)
{
    internal override bool IsChecked => catalogViewModel.IsLargeIconsViewChecked;
    internal override bool IsToggle => true;
}

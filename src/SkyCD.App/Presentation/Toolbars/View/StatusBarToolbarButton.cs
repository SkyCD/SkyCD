using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.View;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.View;

internal sealed class StatusBarToolbarButton(ILocalizationService localizer, StatusBarMenuAction action, MainWindowViewModel catalogViewModel)
    : MenuToolbarButton(ToolbarCommandIds.StatusBar, AppUiKeys.ViewMenu, TextKeys.StatusBar, BuiltInToolbarArtwork.StatusBar, localizer, action)
{
    internal override bool IsChecked => catalogViewModel.IsStatusBarVisible;
    internal override bool IsToggle => true;
}

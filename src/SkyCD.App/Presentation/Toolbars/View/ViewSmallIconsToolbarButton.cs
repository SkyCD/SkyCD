using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.View;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.View;

internal sealed class ViewSmallIconsToolbarButton(ILocalizationService localizer, SmallIconsMenuAction action, MainWindowViewModel catalogViewModel)
    : MenuToolbarButton(ToolbarCommandIds.ViewSmallIcons, AppUiKeys.ViewMenu, TextKeys.SmallIcons2, BuiltInToolbarArtwork.ViewSmallIcons, localizer, action)
{
    internal override bool IsChecked => catalogViewModel.IsSmallIconsViewChecked;
    internal override bool IsToggle => true;
}

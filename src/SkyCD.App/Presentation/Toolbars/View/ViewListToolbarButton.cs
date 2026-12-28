using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.View;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.View;

internal sealed class ViewListToolbarButton(ILocalizationService localizer, ListViewMenuAction action, MainWindowViewModel catalogViewModel)
    : MenuToolbarButton(ToolbarCommandIds.ViewList, AppUiKeys.ViewMenu, TextKeys.List, BuiltInToolbarArtwork.ViewList, localizer, action)
{
    internal override bool IsChecked => catalogViewModel.IsListViewChecked;
    internal override bool IsToggle => true;
}

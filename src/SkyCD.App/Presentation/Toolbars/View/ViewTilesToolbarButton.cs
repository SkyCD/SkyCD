using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.View;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.View;

internal sealed class ViewTilesToolbarButton(ILocalizationService localizer, TilesMenuAction action, MainWindowViewModel catalogViewModel)
    : MenuToolbarButton(ToolbarCommandIds.ViewTiles, AppUiKeys.ViewMenu, TextKeys.Tiles, BuiltInToolbarArtwork.ViewTiles, localizer, action)
{
    internal override bool IsChecked => catalogViewModel.IsTilesViewChecked;
    internal override bool IsToggle => true;
}

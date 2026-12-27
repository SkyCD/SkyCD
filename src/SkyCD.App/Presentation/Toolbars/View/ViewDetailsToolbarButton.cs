using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.View;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.View;

internal sealed class ViewDetailsToolbarButton(ILocalizationService localizer, DetailsViewMenuAction action, MainWindowViewModel catalogViewModel)
    : MenuToolbarButton(ToolbarCommandIds.ViewDetails, AppUiKeys.ViewMenu, TextKeys.Details, BuiltInToolbarArtwork.ViewDetails, localizer, action)
{
    internal override bool IsChecked => catalogViewModel.IsDetailsViewChecked;
    internal override bool IsToggle => true;
}

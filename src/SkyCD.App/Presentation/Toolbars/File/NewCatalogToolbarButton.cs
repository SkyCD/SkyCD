using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.File;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.File;

internal sealed class NewCatalogToolbarButton(ILocalizationService localizer, NewCatalogMenuAction action)
    : MenuToolbarButton(ToolbarCommandIds.NewCatalog, AppUiKeys.FileMenu, TextKeys.New, BuiltInToolbarArtwork.NewCatalog, localizer, action)
{
}

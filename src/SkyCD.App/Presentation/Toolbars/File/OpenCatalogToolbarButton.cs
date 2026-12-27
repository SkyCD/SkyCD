using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.File;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.File;

internal sealed class OpenCatalogToolbarButton(ILocalizationService localizer, OpenCatalogMenuAction action)
    : MenuToolbarButton(ToolbarCommandIds.OpenCatalog, AppUiKeys.FileMenu, TextKeys.Open, BuiltInToolbarArtwork.OpenCatalog, localizer, action)
{
}

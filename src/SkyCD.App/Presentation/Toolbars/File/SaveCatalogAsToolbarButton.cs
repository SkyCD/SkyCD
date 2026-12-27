using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.File;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.File;

internal sealed class SaveCatalogAsToolbarButton(ILocalizationService localizer, SaveCatalogAsMenuAction action)
    : MenuToolbarButton(ToolbarCommandIds.SaveCatalogAs, AppUiKeys.FileMenu, TextKeys.SaveAs, BuiltInToolbarArtwork.SaveCatalogAs, localizer, action)
{
}

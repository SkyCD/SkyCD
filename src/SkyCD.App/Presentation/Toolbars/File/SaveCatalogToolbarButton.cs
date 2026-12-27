using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.File;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.File;

internal sealed class SaveCatalogToolbarButton(ILocalizationService localizer, SaveCatalogMenuAction action)
    : MenuToolbarButton(ToolbarCommandIds.SaveCatalog, AppUiKeys.FileMenu, TextKeys.Save, BuiltInToolbarArtwork.SaveCatalog, localizer, action)
{
}

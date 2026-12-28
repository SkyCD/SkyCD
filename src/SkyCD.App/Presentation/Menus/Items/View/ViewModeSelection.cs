using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Lists;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Menus.Items.View;

internal static class ViewModeSelection
{
    internal static void Apply(MainWindowViewModel catalogViewModel, BrowserViewMode mode, ILocalizationService localizer)
    {
        catalogViewModel.CurrentViewMode = mode;
        var title = mode switch
        {
            BrowserViewMode.SmallIcons => localizer.Get(TextKeys.SmallIcons),
            BrowserViewMode.LargeIcons => localizer.Get(TextKeys.LargeIcons),
            BrowserViewMode.Tiles => localizer.Get(TextKeys.Tiles2),
            BrowserViewMode.List => localizer.Get(TextKeys.List2),
            BrowserViewMode.Details => localizer.Get(TextKeys.Details2),
            _ => mode.ToString()
        };
        catalogViewModel.ShowTransientStatus(localizer.Format(TextKeys.ViewMode, title));
    }
}

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MenuItems.Edit;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.Tools;

internal sealed class FindToolbarButton(ILocalizationService localizer, FindMenuAction action, MainWindowViewModel catalogViewModel)
    : MenuToolbarButton(ToolbarCommandIds.Find, AppUiKeys.ToolsMenu, TextKeys.Find, BuiltInToolbarArtwork.Find, localizer, action)
{
    internal override bool IsChecked => catalogViewModel.IsQuickFilterOpen;
    internal override bool IsToggle => true;

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (catalogViewModel.IsQuickFilterOpen)
        {
            catalogViewModel.CloseQuickFilter();
            return Task.CompletedTask;
        }

        return base.ExecuteAsync(catalog, selection, cancellationToken);
    }
}

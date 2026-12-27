using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Tools;

internal sealed class FillMissingDataMenuAction(ILocalizationService localizer, MainWindowViewModel window)
    : BuiltInMenuItem("skycd.fill-missing-data", AppUiKeys.FillMissingData, localizer)
{
    public override bool CanExecuteInMenu => window.CanFillMissingData();
    public override string? Description => Localizer.Get("core.menu.commands.fill_missing_data");
    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        window.FillMissingData();
        return Task.CompletedTask;
    }
}

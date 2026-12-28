using SkyCD.Presentation.Sources;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class OpenFromOriginalLocationMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.open-from-original-location", AppUiKeys.OpenFromOriginalLocation, "skycd.browser", localizer), IContextualMenuItem
{
    private ActivePane pane;

    public override bool CanExecuteInMenu => catalogViewModel.CanOpenFromOriginalLocation(pane);
    public override string? Key => "open_from_original_location";
    public override object? Parameter => pane;

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        OpenOriginalLocation();
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal OpenFromOriginalLocationMenuAction ForPane(ActivePane targetPane)
    {
        pane = targetPane;
        return this;
    }

    internal void OpenOriginalLocation()
    {
        if (catalogViewModel.GetOriginalLocationEntry(pane) is not { } entry)
        {
            return;
        }

        var attempt = catalogViewModel.OriginalLocations.Open(entry, catalogViewModel.GetAllCatalogEntries());
        if (attempt.Status is OriginalLocationStatus.Missing or OriginalLocationStatus.NoSourcePath)
        {
            catalogViewModel.RequestSourcePaths(attempt.Target);
            return;
        }

        catalogViewModel.ShowOriginalLocationResult(attempt);
    }
}

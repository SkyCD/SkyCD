using SkyCD.Presentation.Sources;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Menus.Context;

internal sealed class OpenFromOriginalLocationMenuItem(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.open-from-original-location", AppUiKeys.OpenFromOriginalLocation, "skycd.browser", localizer), IContextualMenuItem
{
    private ActivePane pane;

    // Defer reading the catalog and resolving source paths until execution.
    public override bool CanExecuteInMenu => catalogViewModel.GetOriginalLocationEntry(pane) is not null;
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

    internal OpenFromOriginalLocationMenuItem ForPane(ActivePane targetPane)
    {
        pane = targetPane;
        return this;
    }

    private void OpenOriginalLocation()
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

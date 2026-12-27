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

internal sealed class OpenFromOriginalLocationMenuAction(ILocalizationService localizer, MainWindowViewModel window, ActivePane pane)
    : BuiltInMenuItem("skycd.open-from-original-location", AppUiKeys.OpenFromOriginalLocation, localizer)
{
    public override bool CanExecuteInMenu => window.CanOpenFromOriginalLocation(pane);
    public override string? Key => "open_from_original_location";
    public override object? Parameter => pane;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        Run();
        return Task.CompletedTask;
    }
    internal void Run()
    {
        if (window.GetOriginalLocationEntry(pane) is not { } entry)
        {
            return;
        }

        var attempt = window.OriginalLocations.Open(entry, window.GetAllCatalogEntries());
        if (attempt.Status is OriginalLocationStatus.Missing or OriginalLocationStatus.NoSourcePath)
        {
            window.RequestSourcePaths(attempt.Target);
            return;
        }

        window.ShowOriginalLocationResult(attempt);
    }
}

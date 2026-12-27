using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Sources;

internal sealed class LiveSourceDestinationMenuAction(ILocalizationService localizer, MainWindowViewModel window, string folderId)
    : BuiltInMenuItem("skycd.live-source-destination", AppUiKeys.LiveSourceDestination, localizer)
{
    public override object? Parameter => folderId;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Run();
        return Task.CompletedTask;
    }
    internal void Run() => window.RequestLiveSourceDestinationDialog(folderId);
}

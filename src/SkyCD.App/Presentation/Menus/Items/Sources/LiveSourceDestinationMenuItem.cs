using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Menus.Items.Sources;

internal sealed class LiveSourceDestinationMenuItem(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.live-source-destination", AppUiKeys.LiveSourceDestination, "skycd.tree", localizer), IContextualMenuItem
{
    private string folderId = string.Empty;

    public override object? Parameter => folderId;

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        catalogViewModel.RequestLiveSourceDestinationDialog(folderId);
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal LiveSourceDestinationMenuItem ForFolder(string id)
    {
        folderId = id;
        return this;
    }
}

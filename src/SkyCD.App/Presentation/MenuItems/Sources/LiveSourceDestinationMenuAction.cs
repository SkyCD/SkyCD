using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Sources;

internal sealed class LiveSourceDestinationMenuAction(MainWindowViewModel window, string folderId)
    : BuiltInMenuItem("skycd.live-source-destination", AppUiKeys.LiveSourceDestination)
{
    public override ICommand Command => window.ChangeLiveSourceDestinationCommand;
    public override object? Parameter => folderId;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.ChangeLiveSourceDestinationCommand.CanExecute(folderId));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.ChangeLiveSourceDestinationCommand.CanExecute(folderId))
        {
            window.ChangeLiveSourceDestinationCommand.Execute(folderId);
        }

        return Task.CompletedTask;
    }
}

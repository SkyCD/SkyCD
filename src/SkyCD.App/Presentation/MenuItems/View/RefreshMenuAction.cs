using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class RefreshMenuAction(MainWindowViewModel window, bool mainMenu)
    : BuiltInMenuItem("skycd.refresh", TextKeys.Refresh)
{
    public override ICommand Command => window.RefreshCommand;
    public override string? InputGesture => mainMenu ? "F5" : null;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.RefreshCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return window.RefreshCommand.CanExecute(null)
            ? window.RefreshCommand.ExecuteAsync(null)
            : Task.CompletedTask;
    }
}

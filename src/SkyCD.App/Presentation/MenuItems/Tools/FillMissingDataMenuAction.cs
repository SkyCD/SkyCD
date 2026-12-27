using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Tools;

internal sealed class FillMissingDataMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.fill-missing-data", AppUiKeys.FillMissingData)
{
    public override ICommand Command => window.FillMissingDataCommand;
    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.FillMissingDataCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.FillMissingDataCommand.CanExecute(null))
        {
            window.FillMissingDataCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}

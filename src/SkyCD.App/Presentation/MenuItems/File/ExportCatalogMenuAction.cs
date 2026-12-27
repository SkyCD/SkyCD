using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.File;

internal sealed class ExportCatalogMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.export-catalog", TextKeys.ExportFileMenu)
{
    public override ICommand Command => window.ExportCatalogCommand;
    public override string? Key => "file_export";
    public override bool Enabled => window.IsExportEnabled;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(Enabled && window.ExportCatalogCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Enabled && window.ExportCatalogCommand.CanExecute(null))
        {
            window.ExportCatalogCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}

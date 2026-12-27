using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.File;

internal sealed class OpenCatalogMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.open-catalog", TextKeys.Open)
{
    public override ICommand Command => window.OpenCatalogCommand;
    public override string? Key => "file_open";
    public override string? InputGesture => "Ctrl+O";
    public override bool Enabled => window.IsOpenEnabled;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(Enabled && window.OpenCatalogCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Enabled && window.OpenCatalogCommand.CanExecute(null))
        {
            window.OpenCatalogCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}

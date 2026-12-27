using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.File;

internal sealed class NewCatalogMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.new-catalog", TextKeys.New)
{
    public override ICommand Command => window.NewCatalogCommand;
    public override string? InputGesture => "Ctrl+N";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.NewCatalogCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.NewCatalogCommand.CanExecute(null))
        {
            window.NewCatalogCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}

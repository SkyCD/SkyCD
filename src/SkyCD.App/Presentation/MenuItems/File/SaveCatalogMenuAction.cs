using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.File;

internal sealed class SaveCatalogMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.save-catalog", TextKeys.Save)
{
    public override ICommand Command => window.SaveCatalogCommand;
    public override string? InputGesture => "Ctrl+S";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.SaveCatalogCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.SaveCatalogCommand.CanExecute(null))
        {
            window.SaveCatalogCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}

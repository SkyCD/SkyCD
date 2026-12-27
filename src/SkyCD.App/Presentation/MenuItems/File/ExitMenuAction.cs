using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.File;

internal sealed class ExitMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.exit", TextKeys.Exit)
{
    public override ICommand Command => window.ExitApplicationCommand;
    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.ExitApplicationCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.ExitApplicationCommand.CanExecute(null))
        {
            window.ExitApplicationCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}

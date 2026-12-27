using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Help;

internal sealed class AboutMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.about", TextKeys.About)
{
    public override ICommand Command => window.OpenAboutCommand;
    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.OpenAboutCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.OpenAboutCommand.CanExecute(null))
        {
            window.OpenAboutCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}

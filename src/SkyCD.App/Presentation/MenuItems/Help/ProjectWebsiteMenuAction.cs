using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Help;

internal sealed class ProjectWebsiteMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.project-website", TextKeys.ProjectWebsiteInSourceForgeNET)
{
    public override ICommand Command => window.OpenProjectWebsiteCommand;
    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.OpenProjectWebsiteCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.OpenProjectWebsiteCommand.CanExecute(null))
        {
            window.OpenProjectWebsiteCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Help;

internal sealed class ProjectWebsiteMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.project-website", TextKeys.ProjectWebsiteInSourceForgeNET)
{
    public override string? Description => LocalizationService.Current.Get("core.menu.commands.source_forge");
    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        window.OpenProjectWebsite();
        return Task.CompletedTask;
    }
}

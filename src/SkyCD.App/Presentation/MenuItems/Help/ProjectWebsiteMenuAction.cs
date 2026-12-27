using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Help;

internal sealed class ProjectWebsiteMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.project-website", TextKeys.ProjectWebsiteInSourceForgeNET, localizer)
{
    public override string? Description => Localizer.Get("core.menu.commands.source_forge");
    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OpenProjectWebsite();
        return Task.CompletedTask;
    }
    internal const string Url = "https://sourceforge.net/projects/skycd/";

    internal void OpenProjectWebsite() => ProjectLinkLauncher.Open(catalogViewModel, Localizer, Url,
        TextKeys.OpeningSourceForgeProjectWebsite, TextKeys.FailedToOpenSourceForgeWebsite);
}

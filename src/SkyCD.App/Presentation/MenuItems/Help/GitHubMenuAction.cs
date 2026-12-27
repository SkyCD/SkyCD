using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Help;

internal sealed class GitHubMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.git-hub", TextKeys.ProjectAreaInGitHub, localizer)
{
    public override string? Description => Localizer.Get("core.menu.commands.git_hub");
    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OpenGitHubProject();
        return Task.CompletedTask;
    }
    internal const string Url = "https://github.com/SkyCD/SkyCD";

    internal void OpenGitHubProject() => ProjectLinkLauncher.Open(catalogViewModel, Localizer, Url,
        TextKeys.OpeningGitHubProjectArea, TextKeys.FailedToOpenGitHubArea);
}

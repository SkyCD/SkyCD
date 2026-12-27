using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Help;

internal sealed class GitHubMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.git-hub", TextKeys.ProjectAreaInGitHub)
{
    public override ICommand Command => window.OpenGithubAreaCommand;
    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.OpenGithubAreaCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.OpenGithubAreaCommand.CanExecute(null))
        {
            window.OpenGithubAreaCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}

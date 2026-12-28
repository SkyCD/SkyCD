using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Help;

internal class ProjectWebsiteMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.project-website", TextKeys.ProjectWebsiteInSourceForgeNET, "Help", localizer)
{
    internal const string ProjectWebsiteUrl = "https://sourceforge.net/projects/skycd/";

    public override string? Description => Localizer.Get("core.menu.commands.source_forge");
    protected virtual string FailedStatusKey => TextKeys.FailedToOpenSourceForgeWebsite;
    protected virtual string OpenedStatusKey => TextKeys.OpeningSourceForgeProjectWebsite;
    protected virtual string TargetUrl => ProjectWebsiteUrl;

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var target = TargetUrl;
        if (TryOpenLink(target))
        {
            catalogViewModel.ShowTransientStatus(Localizer.Get(OpenedStatusKey));
        }
        else
        {
            catalogViewModel.ExternalLinkFailureLog?.Invoke($"Failed to open external link {target}.");
            catalogViewModel.StatusText = Localizer.Format(FailedStatusKey, target);
        }

        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    private bool TryOpenLink(string target)
    {
        try
        {
            return catalogViewModel.ExternalLinkOpener(target, static startInfo =>
            {
                using var process = Process.Start(startInfo);
            });
        }
        catch (Exception exception)
        {
            catalogViewModel.ExternalLinkFailureLog?.Invoke($"External link launcher threw for {target}: {exception.Message}");
            return false;
        }
    }
}

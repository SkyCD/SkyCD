using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.Presentation.Menus;

namespace SkyCD.Presentation.UserInterfaceCommands.Help;

internal sealed class ShowAboutSkyCdCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.about", TextKeys.About, "Help", localizer)
{
    public override string? Description => Localizer.Get("core.menu.commands.about");

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ShowAbout();
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal void ShowAbout()
    {
        if (!catalogViewModel.RequestAbout())
        {
            catalogViewModel.StatusText = Localizer.Get(TextKeys.AboutDialogIsNotImplementedYet);
            return;
        }

        catalogViewModel.StatusText = Localizer.Get(TextKeys.Done);
    }
}

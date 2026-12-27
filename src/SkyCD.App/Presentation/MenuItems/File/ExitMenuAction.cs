using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.File;

internal sealed class ExitMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.exit", TextKeys.Exit, localizer)
{
    public override string? Description => Localizer.Get("core.menu.commands.exit");
    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequestExit();
        return Task.CompletedTask;
    }
    internal event EventHandler? Requested;

    internal void RequestExit()
    {
        catalogViewModel.StatusText = Localizer.Get(TextKeys.ExitRequested);
        Requested?.Invoke(catalogViewModel, EventArgs.Empty);
    }
}

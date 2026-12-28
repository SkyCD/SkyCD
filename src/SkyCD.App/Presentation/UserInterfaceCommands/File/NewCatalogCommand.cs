using SkyCD.Presentation.Toolbars;
using SkyCD.Presentation.Icons;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.UserInterfaceCommands.File;

[ToolbarCategory(AppUiKeys.FileMenu)]
internal sealed class NewCatalogCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(ToolbarCommandIds.NewCatalog, TextKeys.New, "File", localizer,
        BuiltInToolbarArtwork.NewCatalog)
{
    internal event EventHandler? Requested;

    public override string? Description => Localizer.Get("core.menu.commands.new_catalog");
    public override string? InputGesture => "Ctrl+N";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StartNewCatalog();
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal void StartNewCatalog()
    {
        if (Requested is { } request)
        {
            request(catalogViewModel, EventArgs.Empty);
            return;
        }

        catalogViewModel.CompleteNewCatalog();
    }
}

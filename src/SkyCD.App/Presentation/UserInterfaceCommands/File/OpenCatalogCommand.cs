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
internal sealed class OpenCatalogCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(ToolbarCommandIds.OpenCatalog, TextKeys.Open, "File", localizer,
        BuiltInToolbarArtwork.OpenCatalog)
{
    internal event EventHandler? Requested;

    public override bool CanExecuteInMenu => Enabled;
    public override string? Description => Localizer.Get("core.menu.commands.open_catalog");
    public override bool Enabled => catalogViewModel.IsOpenEnabled;
    public override string? InputGesture => "Ctrl+O";
    public override string? Key => "file_open";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        OpenCatalog();
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal void OpenCatalog()
    {
        if (Requested is { } request)
        {
            request(catalogViewModel, EventArgs.Empty);
            return;
        }

        catalogViewModel.CompleteOpenCatalog();
    }
}

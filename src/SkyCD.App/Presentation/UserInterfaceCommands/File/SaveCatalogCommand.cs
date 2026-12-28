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
internal sealed class SaveCatalogCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(ToolbarCommandIds.SaveCatalog, TextKeys.Save, "File", localizer,
        BuiltInToolbarArtwork.SaveCatalog)
{
    internal event EventHandler? Requested;

    public override bool CanExecuteInMenu => catalogViewModel.IsSaveEnabled;
    public override string? Description => Localizer.Get("core.menu.commands.save_catalog");
    public override string? InputGesture => "Ctrl+S";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        SaveCatalog();
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal void SaveCatalog()
    {
        if (Requested is { } request)
        {
            request(catalogViewModel, EventArgs.Empty);
            return;
        }

        if (string.IsNullOrWhiteSpace(catalogViewModel.CurrentCatalogPath))
        {
            catalogViewModel.StatusText = Localizer.Get(TextKeys.UseSaveAsToSelectFileLocation);
            return;
        }

        catalogViewModel.CompleteSaveCatalog(catalogViewModel.CurrentCatalogPath);
    }
}

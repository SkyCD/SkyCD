using SkyCD.Presentation.Toolbars;
using SkyCD.Presentation.Icons;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.UserInterfaceCommands.File;

[ToolbarCategory(AppUiKeys.FileMenu, 3)]
internal sealed class SaveCatalogAsCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(SaveCatalogAsCommand.Id, TextKeys.SaveAs, "File", localizer,
        BuiltInToolbarArtwork.SaveCatalogAs)
{
    internal const string Id = "skycd.save-catalog-as";

    public override bool CanExecuteInMenu => Enabled;
    public override string? Description => Localizer.Get("core.menu.commands.save_catalog_as");
    public override bool Enabled => catalogViewModel.IsSaveAsEnabled;
    public override string? InputGesture => "F12";
    public override string? Key => "file_save_as";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        catalogViewModel.RequestSaveCatalogAs();
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);
}

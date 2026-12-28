using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.Presentation.Menus;

namespace SkyCD.Presentation.UserInterfaceCommands.File;

internal sealed class ExportCatalogCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.export-catalog", TextKeys.ExportFileMenu, "File", localizer)
{
    public override bool CanExecuteInMenu => Enabled;
    public override string? Description => Localizer.Get("core.menu.commands.export_catalog");
    public override bool Enabled => catalogViewModel.IsExportEnabled;
    public override string? Key => "file_export";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        catalogViewModel.RequestExportCatalog();
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);
}

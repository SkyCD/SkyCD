using System;
using System.Linq;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.MediaCache;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.Presentation.Menus.Items;

namespace SkyCD.Presentation.UserInterfaceCommands.Tools;

internal sealed class FillMissingDataCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.fill-missing-data", AppUiKeys.FillMissingData, "Tools", localizer)
{
    internal event Action<CatalogDocument[], MissingDataEditor, CatalogMetadataWorkflow?>? Requested;

    public override bool CanExecuteInMenu => catalogViewModel.CatalogStorage is not null &&
        catalogViewModel.GetSelectedBrowserItems().Any(item => item.Type == CatalogDocumentType.File);
    public override string? Description => Localizer.Get("core.menu.commands.fill_missing_data");

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        OpenMissingDataEditor();
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal void OpenMissingDataEditor()
    {
        if (catalogViewModel.CatalogStorage is not { } repository)
        {
            return;
        }

        var files = catalogViewModel.GetSelectedBrowserItems().Where(item => item.Type == CatalogDocumentType.File).ToArray();
        if (files.Length > 0)
        {
            Requested?.Invoke(files, new MissingDataEditor(repository), catalogViewModel.CatalogMetadataWorkflow);
        }
    }
}

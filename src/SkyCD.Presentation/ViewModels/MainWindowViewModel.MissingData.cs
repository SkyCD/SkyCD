using System;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.MediaCache;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    public event Action<CatalogDocument[], MissingDataEditor, AiDescriptionService?, CatalogMetadataWorkflow?>? FillMissingDataRequested;

    private bool CanFillMissingData() =>
        catalogRepository is not null && GetSelectedBrowserItems().Any(item => item.Type == CatalogDocumentType.File);

    [RelayCommand(CanExecute = nameof(CanFillMissingData))]
    private void FillMissingData()
    {
        if (catalogRepository is null)
        {
            return;
        }

        var files = GetSelectedBrowserItems().Where(item => item.Type == CatalogDocumentType.File).ToArray();
        if (files.Length > 0)
        {
            FillMissingDataRequested?.Invoke(files, new MissingDataEditor(catalogRepository, mediaCacheStore),
                aiDescriptionService, catalogMetadataWorkflow);
        }
    }

    public void RefreshMissingData() => RefreshBrowserItemsForSelection(preserveViewport: true);
}

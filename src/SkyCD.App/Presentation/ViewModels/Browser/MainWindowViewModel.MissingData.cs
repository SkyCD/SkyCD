using System;
using SkyCD.Documents;
using SkyCD.Presentation.MediaCache;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    public event Action<CatalogDocument[], MissingDataEditor, CatalogMetadataWorkflow?>? FillMissingDataRequested;

    internal void RequestFillMissingData(CatalogDocument[] files, MissingDataEditor editor) =>
        FillMissingDataRequested?.Invoke(files, editor, catalogMetadataWorkflow);

    public void RefreshMissingData() => RefreshBrowserItemsForSelection(preserveViewport: true);
}

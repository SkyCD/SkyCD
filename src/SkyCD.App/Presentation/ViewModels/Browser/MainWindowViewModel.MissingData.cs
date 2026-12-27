using System;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.MenuItems.Tools;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    public event Action<CatalogDocument[], MissingDataEditor, CatalogMetadataWorkflow?>? FillMissingDataRequested
    {
        add => ResolveMenuAction<FillMissingDataMenuAction>().Requested += value;
        remove => ResolveMenuAction<FillMissingDataMenuAction>().Requested -= value;
    }

    internal CatalogMetadataWorkflow? CatalogMetadataWorkflow => catalogMetadataWorkflow;

    private bool CanFillMissingData() => ResolveMenuAction<FillMissingDataMenuAction>().CanExecuteInMenu;

    [RelayCommand(CanExecute = nameof(CanFillMissingData))]
    private void FillMissingData() => ResolveMenuAction<FillMissingDataMenuAction>().OpenMissingDataEditor();

    public void RefreshMissingData() => RefreshBrowserItemsForSelection(preserveViewport: true);
}

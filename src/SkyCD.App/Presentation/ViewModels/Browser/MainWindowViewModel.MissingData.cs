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
        add => ResolveMenuAction<FillMissingDataMenuItem>().Requested += value;
        remove => ResolveMenuAction<FillMissingDataMenuItem>().Requested -= value;
    }

    internal CatalogMetadataWorkflow? CatalogMetadataWorkflow => catalogMetadataWorkflow;

    private bool CanFillMissingData() => ResolveMenuAction<FillMissingDataMenuItem>().CanExecuteInMenu;

    [RelayCommand(CanExecute = nameof(CanFillMissingData))]
    private void FillMissingData() => ResolveMenuAction<FillMissingDataMenuItem>().OpenMissingDataEditor();

    public void RefreshMissingData() => RefreshBrowserItemsForSelection(preserveViewport: true);
}

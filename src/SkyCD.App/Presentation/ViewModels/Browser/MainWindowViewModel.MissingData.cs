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
        add => CreateMenuAction<FillMissingDataMenuAction>().Requested += value;
        remove => CreateMenuAction<FillMissingDataMenuAction>().Requested -= value;
    }

    internal CatalogMetadataWorkflow? CatalogMetadataWorkflow => catalogMetadataWorkflow;

    private bool CanFillMissingData() => CreateMenuAction<FillMissingDataMenuAction>().CanExecuteInMenu;

    [RelayCommand(CanExecute = nameof(CanFillMissingData))]
    private void FillMissingData() => CreateMenuAction<FillMissingDataMenuAction>().Run();

    public void RefreshMissingData() => RefreshBrowserItemsForSelection(preserveViewport: true);
}

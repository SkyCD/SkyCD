using System;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.UserInterfaceCommands.Tools;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    public event Action<CatalogDocument[], MissingDataEditor, CatalogMetadataWorkflow?>? FillMissingDataRequested
    {
        add => ResolveMenuAction<FillMissingDataCommand>().Requested += value;
        remove => ResolveMenuAction<FillMissingDataCommand>().Requested -= value;
    }

    internal CatalogMetadataWorkflow? CatalogMetadataWorkflow => catalogMetadataWorkflow;

    private bool CanFillMissingData() => ResolveMenuAction<FillMissingDataCommand>().CanExecuteInMenu;

    [RelayCommand(CanExecute = nameof(CanFillMissingData))]
    private void FillMissingData() => ResolveMenuAction<FillMissingDataCommand>().OpenMissingDataEditor();

    public void RefreshMissingData() => RefreshBrowserItemsForSelection(preserveViewport: true);
}

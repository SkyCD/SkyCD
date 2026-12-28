using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Plugin.Host.Modal;
using SkyCD.Presentation.Toolbars.Tools;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    public IAsyncRelayCommand AdvancedFindCatalogCommand =>
        GetBuiltInToolbarCommand(ResolveToolbarButton<AdvancedFindToolbarButton>());

    public void RefreshPluginModalServices(ModalExtensionManager manager)
    {
        var advancedFind = ResolveToolbarButton<AdvancedFindToolbarButton>();
        advancedFind.UpdateModalServices(manager);
        GetBuiltInToolbarCommand(advancedFind).NotifyCanExecuteChanged();
    }

    internal bool SelectCatalogItem(string id)
    {
        if (FindCatalogDocument(id) is not { } document)
        {
            return false;
        }

        BrowserTreeNode? parent = null;
        if (!string.IsNullOrEmpty(document.ParentId) &&
            !treeNodesByKey.TryGetValue(document.ParentId, out parent))
        {
            return false;
        }

        CloseQuickFilter();
        if (parent is not null)
        {
            ExpandAncestors(parent.Key);
            parent.IsExpanded = true;
        }

        if (ReferenceEquals(SelectedTreeNode, parent))
        {
            RefreshBrowserItemsForSelection();
        }
        else
        {
            SelectedTreeNode = parent;
        }
        if (BrowserItems.FirstOrDefault(item => item.Id == id) is not { } item)
        {
            return false;
        }

        SelectedBrowserItem = item;
        SelectedBrowserItems = new List<CatalogDocument> { item };
        FocusBrowserRequested?.Invoke(this, EventArgs.Empty);
        return true;
    }
}

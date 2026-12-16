using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Plugin.Host.Modal;
using SkyCD.Presentation.Localization;
using SkyCD.SDK.Capabilities.Modal;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    private const string AdvancedSearchModalId = "skycd.advanced-search";
    private ModalExtensionManager? modalExtensions;
    private bool canAdvancedFindCatalog;

    public void RefreshPluginModalServices(ModalExtensionManager manager)
    {
        modalExtensions = manager;
        canAdvancedFindCatalog = manager.GetModalRegistrations().Any(
            modal => modal.ModalId == AdvancedSearchModalId);
        AdvancedFindCatalogCommand.NotifyCanExecuteChanged();
    }

    private bool CanAdvancedFindCatalog() => canAdvancedFindCatalog;

    [RelayCommand(CanExecute = nameof(CanAdvancedFindCatalog))]
    private async Task AdvancedFindCatalogAsync()
    {
        if (!canAdvancedFindCatalog || modalExtensions is not { } manager)
        {
            return;
        }

        var result = await manager.OpenAsync(new ModalOpenRequest
        {
            ModalId = AdvancedSearchModalId
        }, Timeout.InfiniteTimeSpan);
        if (!result.Success && !result.Canceled)
        {
            StatusText = LocalizationService.Current.Format(TextKeys.AdvancedFindFailed, result.Error ?? string.Empty);
        }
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

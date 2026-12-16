using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using SkyCD.Core.Catalog;
using SkyCD.Documents.Collections;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Host.Modal;
using SkyCD.Presentation.Collections;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Search;
using SkyCD.Presentation.Search.Exceptions;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Catalog.Search;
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

    internal ICatalogSearchSession CreateAdvancedSearchSession(
        IReadOnlySet<string>? secretNames = null, Func<bool>? isCurrent = null)
    {
        var documents = ProjectLocations(GetAllCatalogEntries()).Select(document => document.WithProperties(
            new PropertiesCollection(CatalogRecordProjection.Read(document, secretNames: secretNames).Properties
                .ToDictionary(StringComparer.Ordinal)))).ToArray();
        return new AdvancedSearchSession(this, documents, BuildContributedSearchFields(),
            SelectedTreeNode?.Key ?? string.Empty, collectionService, isCurrent);
    }

    private sealed class AdvancedSearchSession(
        MainWindowViewModel owner,
        IReadOnlyList<CatalogDocument> documents,
        IReadOnlyList<ContributedSearchFieldDefinition> fields,
        string subtreeId,
        VirtualCollectionService? collections, Func<bool>? isCurrent) : ICatalogSearchSession
    {
        public string SubtreeId => subtreeId;

        public string GetSubtreeLabel(string id) => id.Length == 0
            ? LocalizationService.Current.Get(AppUiKeys.CatalogRoot)
            : documents.FirstOrDefault(entry => entry.Id == id)?.Name ?? id;

        public IReadOnlyList<AdvancedSearchField> Fields { get; } =
            [.. fields.Select(field => new AdvancedSearchField(field.Key, field.Title, field.SelectValue is not null))];

        public bool CanSave => collections is not null;

        public bool IsValidSize(string value) => AdvancedCatalogSearchService.ParseSizeBytes(value) is not null;

        public Task<IReadOnlyList<AdvancedSearchMatch>> SearchAsync(
            AdvancedCatalogQuery query, CancellationToken cancellationToken) =>
            Task.Run<IReadOnlyList<AdvancedSearchMatch>>(() =>
            {
                var index = new CatalogSearchIndex();
                index.Rebuild(documents);
                return AdvancedCatalogSearchService.SearchAll(
                    index, query, cancellationToken: cancellationToken, contributedFields: fields)
                    .Select(match => new AdvancedSearchMatch(match.Document.Id, match.Document.Name, match.FullPath,
                        match.Document.Size, (CatalogRecordKind)match.Document.Type, match.Document.DisplayType,
                        match.Document.Status))
                    .ToArray();
            }, cancellationToken);

        public IReadOnlyList<SavedCatalogSearch> GetSavedSearches() => OnCurrentCatalog<IReadOnlyList<SavedCatalogSearch>>(() =>
            collections?.GetCollections().Where(collection => collection.Kind == VirtualCollectionKind.Dynamic)
                .Select(collection => new SavedCatalogSearch(collection.Id, collection.Name)).ToArray() ?? []);

        public AdvancedCatalogQuery Load(string id) =>
            OnCurrentCatalog(() => RequireCollections().GetDynamicQuery(id));

        public void Save(string name, AdvancedCatalogQuery query) => OnCurrentCatalog(() =>
        {
            RequireCollections().CreateDynamicCollection(name, query);
            OnSavedSearchChanged();
            return true;
        });

        public void Update(string id, AdvancedCatalogQuery query) => OnCurrentCatalog(() =>
        {
            RequireCollections().UpdateDynamicCollection(id, query);
            OnSavedSearchChanged();
            return true;
        });

        public void Navigate(string id) => OnCurrentCatalog(() =>
        {
            if (owner.FindCatalogDocument(id) is not { } document)
            {
                return false;
            }

            BrowserTreeNode? parent = null;
            if (!string.IsNullOrEmpty(document.ParentId) &&
                !owner.treeNodesByKey.TryGetValue(document.ParentId, out parent))
            {
                return false;
            }

            owner.CloseQuickFilter();
            if (parent is not null)
            {
                owner.ExpandAncestors(parent.Key);
                parent.IsExpanded = true;
            }

            if (ReferenceEquals(owner.SelectedTreeNode, parent))
            {
                owner.RefreshBrowserItemsForSelection();
            }
            else
            {
                owner.SelectedTreeNode = parent;
            }
            if (owner.BrowserItems.FirstOrDefault(item => item.Id == id) is not { } item)
            {
                return false;
            }

            owner.SelectedBrowserItem = item;
            owner.SelectedBrowserItems = new List<CatalogDocument> { item };
            owner.FocusBrowserRequested?.Invoke(owner, EventArgs.Empty);
            return true;
        });

        private T OnCurrentCatalog<T>(Func<T> action) => isCurrent is null ? action() : Dispatcher.UIThread.Invoke(() =>
        {
            if (!isCurrent())
            {
                throw new CatalogSearchSessionExpiredException();
            }
            return action();
        });

        private VirtualCollectionService RequireCollections() => collections ?? throw new SavedSearchException();

        private void OnSavedSearchChanged()
        {
            owner.MarkCatalogEdited(isUndoRecorded: false);
            owner.RefreshCollectionsMenuItems();
        }
    }
}

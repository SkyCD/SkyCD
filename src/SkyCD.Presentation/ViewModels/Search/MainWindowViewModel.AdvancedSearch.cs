using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Host.Modal;
using SkyCD.Presentation.Collections;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Search;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Catalog.Search;
using SkyCD.SDK.Capabilities.Modal;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    private ModalExtensionManager? modalExtensions;
    private bool canAdvancedFindCatalog;

    public void RefreshPluginModalServices(ModalExtensionManager manager)
    {
        modalExtensions = manager;
        canAdvancedFindCatalog = manager.GetModalRegistrations().Any(
            modal => modal.ModalId == IAdvancedSearchSession.ModalId);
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
            ModalId = IAdvancedSearchSession.ModalId,
            Input = new ModalPayload(IAdvancedSearchSession.ModalId, CreateAdvancedSearchSession())
        }, Timeout.InfiniteTimeSpan);
        if (!result.Success && !result.Canceled)
        {
            StatusText = LocalizationService.Current.Format(TextKeys.AdvancedFindFailed, result.Error ?? string.Empty);
        }
    }

    internal IAdvancedSearchSession CreateAdvancedSearchSession() => new AdvancedSearchSession(
        this, ProjectLocations(GetAllCatalogEntries()), BuildContributedSearchFields(),
        SelectedTreeNode?.Key ?? string.Empty, collectionService);

    private sealed class AdvancedSearchSession(
        MainWindowViewModel owner,
        IReadOnlyList<CatalogDocument> documents,
        IReadOnlyList<ContributedSearchFieldDefinition> fields,
        string subtreeId,
        VirtualCollectionService? collections) : IAdvancedSearchSession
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

        public IReadOnlyList<SavedCatalogSearch> GetSavedSearches() =>
            collections?.GetCollections().Where(collection => collection.Kind == VirtualCollectionKind.Dynamic)
                .Select(collection => new SavedCatalogSearch(collection.Id, collection.Name)).ToArray() ?? [];

        public AdvancedCatalogQuery Load(string id) => RequireCollections().GetDynamicQuery(id);

        public void Save(string name, AdvancedCatalogQuery query)
        {
            RequireCollections().CreateDynamicCollection(name, query);
            OnSavedSearchChanged();
        }

        public void Update(string id, AdvancedCatalogQuery query)
        {
            RequireCollections().UpdateDynamicCollection(id, query);
            OnSavedSearchChanged();
        }

        public void Navigate(string id)
        {
            if (documents.FirstOrDefault(entry => entry.Id == id) is { } document)
            {
                owner.NavigateToFindResult(new CatalogFindResult(document, string.Empty, string.Empty));
            }
        }

        private VirtualCollectionService RequireCollections() => collections ?? throw new SavedSearchException();

        private void OnSavedSearchChanged()
        {
            owner.MarkCatalogEdited(isUndoRecorded: false);
            owner.RefreshCollectionsMenuItems();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Core.Catalog;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels.PropertiesTabs;
using SkyCD.SDK.Plugins;
using SkyCD.UI.Localization;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    /// <summary>Persists the built-in tab edits and coordinates one undo group for all tab sessions.</summary>
    private sealed class PropertiesCatalogEdit : IPropertiesCatalogEdit
    {
        private readonly MainWindowViewModel owner;
        private readonly PropertiesDialogViewModel dialog;
        private readonly string? selectedId;
        private readonly bool isTreeProperties;
        private readonly string title;
        private readonly PropertiesEditTransaction transaction;
        private readonly bool hadCommentOverride;
        private readonly string? originalCommentOverride;
        private readonly CatalogDocument? inMemoryOriginal;
        private readonly string originalNodeKey;
        private readonly Dictionary<string, string>? originalRenames;
        private bool changed;
        private bool hasUntrackedChange;

        internal PropertiesCatalogEdit(MainWindowViewModel owner, PropertiesDialogViewModel dialog, string? selectedId, bool isTreeProperties)
        {
            this.owner = owner;
            this.dialog = dialog;
            this.selectedId = selectedId;
            this.isTreeProperties = isTreeProperties;
            title = LocalizationService.Current.Get(TextKeys.Properties);
            transaction = new PropertiesEditTransaction(owner.UndoManager, title);
            hadCommentOverride = owner.commentsByObjectKey.TryGetValue(dialog.ObjectKey, out originalCommentOverride);
            inMemoryOriginal = owner.catalogRepository is null ? owner.FindCatalogDocument(selectedId ?? string.Empty) : null;
            originalNodeKey = owner.SelectedTreeNode?.Key ?? string.Empty;
            originalRenames = owner.catalogRepository is null && owner.renamedBrowserItemNamesByNodeKey.TryGetValue(originalNodeKey, out var renames)
                ? new Dictionary<string, string>(renames, renames.Comparer) : null;
        }

        public void CommitGeneral(bool nameChanged, bool commentsChanged, bool ratingChanged)
        {
            owner.RunCatalogEdit(title, () =>
            {
                var hasStoredDocument = ApplyEntryProperties(previous =>
                {
                    var edits = previous.ToDictionary(property => property.Key, property => property.Value, StringComparer.Ordinal);
                    if (ratingChanged) dialog.ApplyRating(edits);
                    if (commentsChanged) edits[KnownPropertyKeys.Comment] = dialog.Comments;
                    return edits;
                });
                if (nameChanged)
                {
                    changed |= owner.ApplyBrowserItemRenameIfNeeded(dialog, selectedId);
                }
                if (commentsChanged)
                {
                    owner.commentsByObjectKey[dialog.ObjectKey] = dialog.Comments;
                    hasUntrackedChange |= !hasStoredDocument;
                    changed = true;
                }
            });
        }

        public void CommitCustomProperties(IReadOnlyDictionary<string, string?> changes) => owner.RunCatalogEdit(title, () =>
            ApplyEntryProperties(previous =>
            {
                var edits = previous.ToDictionary(property => property.Key, property => property.Value, StringComparer.Ordinal);
                foreach (var (name, value) in changes) edits[name] = value;
                return edits;
            }));

        public void CommitSourceRefresh() => owner.RunCatalogEdit(title, () =>
            ApplyEntryProperties(previous =>
            {
                var edits = previous.ToDictionary(property => property.Key, property => property.Value, StringComparer.Ordinal);
                edits[InternetSourceRefreshSettings.IntervalKey] = (int)dialog.InternetSourceSyncMinutes;
                return edits;
            }));

        public void CommitTags()
        {
            owner.RunCatalogEdit(title, () =>
            {
                if (!dialog.HasTagsTab || owner.tagService is null || owner.catalogRepository is null || isTreeProperties || selectedId is null) return;
                var oldTagIds = owner.tagService.GetEntryTagIds(selectedId);
                var newTagIds = dialog.GetAssignedTagIds();
                if (oldTagIds.SequenceEqual(newTagIds, StringComparer.Ordinal)) return;
                owner.tagService.SetEntryTags(selectedId, newTagIds);
                if (owner.catalogRepository.Get(selectedId) is { } tagged)
                {
                    owner.UndoManager?.RecordTagsChange(tagged, oldTagIds, newTagIds);
                }
                changed = true;
            });
        }

        private bool ApplyEntryProperties(Func<PropertiesCollection, Dictionary<string, object?>> buildEdits)
        {
            if (selectedId is null) return false;
            var storedDocument = owner.catalogRepository?.Get(selectedId);
            var document = storedDocument ?? owner.inMemoryCatalogEntries?.FirstOrDefault(item => item.Id == selectedId);
            if (document is null) return false;
            var previous = document.Properties;
            var properties = previous.WithValues(buildEdits(previous));
            if (previous.SequenceEqual(properties)) return storedDocument is not null;
            var updated = document.WithProperties(properties);
            if (owner.catalogRepository is not null)
            {
                owner.catalogRepository.Save(updated.Id, updated);
            }
            else if (owner.inMemoryCatalogEntries is not null)
            {
                var index = owner.inMemoryCatalogEntries.IndexOf(document);
                if (index >= 0) owner.inMemoryCatalogEntries[index] = updated;
            }
            owner.UndoManager?.RecordPropertyChanges(updated, previous);
            changed = true;
            return storedDocument is not null;
        }

        internal async Task<bool> CommitAsync(Func<Task<bool>> commit)
        {
            if (!await transaction.CommitAsync(commit)) return false;
            changed |= transaction.HasCommittedChanges;
            hasUntrackedChange |= transaction.HasUntrackedChanges;
            if (changed)
            {
                owner.UpdateUndoRedoState();
                owner.RefreshBrowserItemsForSelection();
                owner.RefreshTagsMenuItems();
                owner.MarkCatalogEdited(isUndoRecorded: !hasUntrackedChange);
            }
            owner.StatusText = DefaultStatusText;
            return true;
        }

        internal void Cancel()
        {
            var pendingChanges = transaction.HasPendingChanges;
            try { transaction.Cancel(); }
            catch (Exception exception)
            {
                PluginFailure.Publish(typeof(PropertiesEditTransaction), "catalog", exception);
                owner.MarkCatalogEdited(isUndoRecorded: false);
            }
            if (!changed && !pendingChanges) return;

            if (hadCommentOverride) owner.commentsByObjectKey[dialog.ObjectKey] = originalCommentOverride!;
            else owner.commentsByObjectKey.Remove(dialog.ObjectKey);
            if (owner.catalogRepository is null)
            {
                if (inMemoryOriginal is not null && owner.inMemoryCatalogEntries is not null)
                {
                    var index = owner.inMemoryCatalogEntries.FindIndex(item => item.Id == inMemoryOriginal.Id);
                    if (index >= 0) owner.inMemoryCatalogEntries[index] = inMemoryOriginal;
                }
                if (originalRenames is not null) owner.renamedBrowserItemNamesByNodeKey[originalNodeKey] = originalRenames;
                else owner.renamedBrowserItemNamesByNodeKey.Remove(originalNodeKey);
            }
            owner.RefreshTreeNodes();
            owner.RefreshBrowserItemsForSelection();
            owner.RefreshTagsMenuItems();
        }
    }
}

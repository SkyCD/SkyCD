using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Staging;
using SkyCD.Presentation.UndoRedo;

namespace SkyCD.Presentation.Catalog;

/// <summary>Coordinates persisted edits and their undo history for an open catalog.</summary>
internal sealed class CatalogEditSession(CatalogDocumentRepository repository, CatalogUndoManager? undoManager)
{
    private const int ProgressReportInterval = 100;
    private readonly CatalogScanPublisher publisher = new();

    internal CatalogUndoManager? UndoManager => undoManager;

    internal void Apply(string displayName, Action edit)
    {
        if (undoManager?.History.ScopedTransaction is { } transaction)
        {
            var checkpoint = transaction.Actions.Count;
            try { DatabaseGate.InBatch(repository.Collection.Database, edit); }
            catch
            {
                transaction.DiscardActionsFrom(checkpoint);
                throw;
            }
            return;
        }
        undoManager?.BeginTransaction(displayName);
        try
        {
            DatabaseGate.InBatch(repository.Collection.Database, edit);
            undoManager?.CommitTransaction();
        }
        catch
        {
            undoManager?.RollbackTransaction();
            throw;
        }
    }

    internal ScanPublishResult Publish(IReadOnlyList<CatalogDocument> documents,
        CancellationToken cancellationToken, Action<CatalogDocument>? publishMetadata) =>
        publisher.PublishDirect(documents, repository, new ScanPublishOptions { CancellationToken = cancellationToken },
            undoManager?.History, publishMetadata);

    internal ScanPublishResult PublishStaged(IStagingStore store, string sessionId, ScanPublishOptions? options,
        IReadOnlyList<CatalogDocument> documents, Action<CatalogDocument>? publishMetadata) =>
        publisher.PublishStaged(store, sessionId, repository, options, undoManager?.History, documents, publishMetadata);

    internal bool RecordDeletion(IReadOnlyList<CatalogDocument> documents) =>
        undoManager?.RecordDeletion(documents) ?? true;

    internal IReadOnlyList<CatalogDocument> DeleteEntry(string entryId, IProgress<int>? progress) =>
        repository.Get(entryId) is { } entry ? DeleteEntries([entry], progress) : [];

    /// <summary>
    /// Deletes the given entries together with every descendant, and returns the complete set of documents
    /// that was removed.
    /// </summary>
    /// <returns>
    /// The authoritative snapshot of everything deleted, which is what undo has to restore. Returning it is
    /// the point: the caller cannot reconstruct the descendant set afterwards, because the records are gone.
    /// Documents are read from the repository rather than taken from the caller's list, so the snapshot holds
    /// what was actually stored and not a view-model overlay copy.
    /// </returns>
    internal IReadOnlyList<CatalogDocument> DeleteEntries(IReadOnlyList<CatalogDocument> items,
        IProgress<int>? progress)
    {
        if (items.Count == 0)
        {
            return [];
        }

        var itemIds = items
            .Select(static entry => entry.Id)
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var descendants = repository.GetDescendantsOf(itemIds);
        var descendantsById = new Dictionary<string, CatalogDocument>(StringComparer.Ordinal);
        foreach (var descendant in descendants)
        {
            if (!string.IsNullOrWhiteSpace(descendant.Id))
            {
                descendantsById.TryAdd(descendant.Id, descendant);
            }
        }

        var allIdsToDelete = itemIds
            .Concat(descendantsById.Keys)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        // The snapshot reuses the documents the descendant walk already loaded; only the selected roots need
        // their own read. One Get per removed id was most of the UI time for a large subtree.
        var rootsById = new Dictionary<string, CatalogDocument>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (!string.IsNullOrWhiteSpace(item.Id))
            {
                rootsById[item.Id] = repository.Get(item.Id) ?? item;
            }
        }

        var snapshot = new List<CatalogDocument>(allIdsToDelete.Length);
        foreach (var id in allIdsToDelete)
        {
            if (rootsById.TryGetValue(id, out var root))
            {
                snapshot.Add(root);
            }
            else if (descendantsById.TryGetValue(id, out var descendant))
            {
                snapshot.Add(descendant);
            }
        }

        var total = allIdsToDelete.Length;
        var processed = 0;
        DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            foreach (var id in allIdsToDelete)
            {
                using var descendantDocument = repository.Collection.GetDocument(id);
                if (descendantDocument is not null)
                {
                    repository.Collection.Delete(descendantDocument);
                }

                processed++;
                if (progress is not null && (processed % ProgressReportInterval == 0 || processed == total))
                {
                    progress.Report(Math.Clamp(processed * 100 / total, 0, 100));
                }
            }
        });
        repository.InvalidateSnapshot();

        return snapshot;
    }
}

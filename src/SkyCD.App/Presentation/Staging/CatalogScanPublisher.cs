using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.UndoRedo;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Staging.Exceptions;
using SkyCD.Presentation.UndoRedo.Actions;

namespace SkyCD.Presentation.Staging;

public sealed class CatalogScanPublisher(CatalogEntryMerger? entryMerger = null)
{
    private readonly CatalogEntryMerger entryMerger = entryMerger ?? new CatalogEntryMerger();

    public ScanStagingSession StartSession(
        IStagingStore store,
        string? sourcePathOrAddress = null,
        string? targetParentId = null,
        string? mediaName = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        return store.CreateSession(sourcePathOrAddress, targetParentId, mediaName);
    }

    public void StageDocuments(
        IStagingStore store,
        string sessionId,
        IEnumerable<CatalogDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(documents);

        store.StageDocuments(sessionId, documents);
    }

    public ScanPublishResult Publish(
        IStagingStore store,
        string sessionId,
        CatalogDocumentRepository repository,
        ScanPublishOptions? options = null,
        UndoRedoHistory? undoHistory = null) =>
        PublishStaged(store, sessionId, repository, options, undoHistory);

    internal ScanPublishResult PublishStaged(
        IStagingStore store,
        string sessionId,
        CatalogDocumentRepository repository,
        ScanPublishOptions? options,
        UndoRedoHistory? undoHistory,
        IReadOnlyList<CatalogDocument>? enrichedDocuments = null,
        Action<CatalogDocument>? publishMetadata = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(repository);

        var session = store.GetSession(sessionId)
            ?? throw new StagingSessionNotFoundException(sessionId);

        if (session.Status == ScanStagingSessionStatus.Committed)
        {
            throw new StagingSessionAlreadyCommittedException(sessionId);
        }

        if (session.Status is ScanStagingSessionStatus.Cancelled or ScanStagingSessionStatus.Abandoned)
        {
            throw new StagingSessionAlreadyClosedException(sessionId);
        }

        options ??= new ScanPublishOptions();
        var stagedDocs = enrichedDocuments ?? store.GetStagedDocuments(sessionId);

        var result = PublishDocumentsInternal(
            stagedDocs,
            session.GenerationId,
            repository,
            options,
            undoHistory,
            publishMetadata);

        session.Status = ScanStagingSessionStatus.Committed;
        session.IsIncomplete = result.IsIncomplete;
        session.ErrorSummary = result.ErrorSummary;
        store.UpdateSession(session);
        store.DropSession(sessionId);

        return result;
    }

    public ScanPublishResult PublishDirect(
        IReadOnlyList<CatalogDocument> documents,
        CatalogDocumentRepository repository,
        ScanPublishOptions? options = null,
        UndoRedoHistory? undoHistory = null) =>
        PublishDirect(documents, repository, options, undoHistory, null);

    internal ScanPublishResult PublishDirect(
        IReadOnlyList<CatalogDocument> documents,
        CatalogDocumentRepository repository,
        ScanPublishOptions? options,
        UndoRedoHistory? undoHistory,
        Action<CatalogDocument>? publishMetadata)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(repository);

        options ??= new ScanPublishOptions();
        var generationId = $"gen-{Guid.NewGuid():N}";

        return PublishDocumentsInternal(
            documents,
            generationId,
            repository,
            options,
            undoHistory,
            publishMetadata);
    }

    public ScanPublishResult? CancelSession(
        IStagingStore store,
        string sessionId,
        bool keepPartial,
        CatalogDocumentRepository? repository = null,
        ScanPublishOptions? options = null,
        UndoRedoHistory? undoHistory = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        var session = store.GetSession(sessionId)
            ?? throw new StagingSessionNotFoundException(sessionId);

        if (session.Status == ScanStagingSessionStatus.Committed)
        {
            throw new StagingSessionAlreadyCommittedException(sessionId);
        }

        if (keepPartial && repository is not null)
        {
            options = new ScanPublishOptions
            {
                KeepPartialOnFailureOrCancel = true,
                IsIncomplete = true,
                ErrorSummary = options?.ErrorSummary ?? "Scan cancelled by user",
                BatchSize = options?.BatchSize ?? 1000,
                PreserveUserMetadata = options?.PreserveUserMetadata ?? true
            };

            return Publish(store, sessionId, repository, options, undoHistory);
        }

        session.Status = ScanStagingSessionStatus.Cancelled;
        session.ErrorSummary = "Scan cancelled by user";
        store.UpdateSession(session);
        store.DropSession(sessionId);
        return null;
    }

    public ScanPublishResult? FailSession(
        IStagingStore store,
        string sessionId,
        string errorSummary,
        bool keepPartial,
        CatalogDocumentRepository? repository = null,
        ScanPublishOptions? options = null,
        UndoRedoHistory? undoHistory = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        var session = store.GetSession(sessionId)
            ?? throw new StagingSessionNotFoundException(sessionId);

        if (session.Status == ScanStagingSessionStatus.Committed)
        {
            throw new StagingSessionAlreadyCommittedException(sessionId);
        }

        if (keepPartial && repository is not null)
        {
            options = new ScanPublishOptions
            {
                KeepPartialOnFailureOrCancel = true,
                IsIncomplete = true,
                ErrorSummary = errorSummary,
                BatchSize = options?.BatchSize ?? 1000,
                PreserveUserMetadata = options?.PreserveUserMetadata ?? true
            };

            return Publish(store, sessionId, repository, options, undoHistory);
        }

        session.Status = ScanStagingSessionStatus.Failed;
        session.ErrorSummary = errorSummary;
        store.UpdateSession(session);
        store.DropSession(sessionId);
        return null;
    }

    public void AbandonSession(IStagingStore store, string sessionId)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        var session = store.GetSession(sessionId);
        if (session is not null)
        {
            session.Status = ScanStagingSessionStatus.Abandoned;
            store.UpdateSession(session);
        }

        store.DropSession(sessionId);
    }

    private ScanPublishResult PublishDocumentsInternal(
        IReadOnlyList<CatalogDocument> documents,
        string generationId,
        CatalogDocumentRepository repository,
        ScanPublishOptions options,
        UndoRedoHistory? undoHistory,
        Action<CatalogDocument>? publishMetadata)
    {
        options.CancellationToken.ThrowIfCancellationRequested();

        if (documents.Count == 0)
        {
            return new ScanPublishResult
            {
                GenerationId = generationId,
                PublishedDocumentsCount = 0,
                InsertedDocumentsCount = 0,
                UpdatedDocumentsCount = 0,
                IsIncomplete = options.IsIncomplete,
                ErrorSummary = options.ErrorSummary,
                PublishedDocuments = []
            };
        }

        var existingDocuments = repository.GetAll();
        var existingById = existingDocuments.ToDictionary(d => d.Id, StringComparer.Ordinal);

        var mergedDocuments = entryMerger.Merge(
            documents,
            existingDocuments,
            preserveUserMetadata: options.PreserveUserMetadata,
            isIncomplete: options.IsIncomplete,
            errorSummary: options.ErrorSummary);

        if (!options.IsIncomplete)
        {
            mergedDocuments = IncludeRetainedChildrenInTotals(existingDocuments, mergedDocuments);
        }

        var inserted = new List<CatalogDocument>();
        var updated = new List<(CatalogDocument Previous, CatalogDocument Updated)>();

        foreach (var doc in mergedDocuments)
        {
            if (existingById.TryGetValue(doc.Id, out var prev))
            {
                updated.Add((prev, doc));
            }
            else
            {
                inserted.Add(doc);
            }
        }

        try
        {
            // Keep every chunk in one transaction so later failures roll back earlier writes.
            DatabaseGate.InBatch(repository.Collection.Database, () =>
            {
                var batchSize = Math.Max(1, options.BatchSize);
                for (var i = 0; i < mergedDocuments.Count;)
                {
                    options.CancellationToken.ThrowIfCancellationRequested();
                    var end = i + Math.Min(batchSize, mergedDocuments.Count - i);
                    for (; i < end; i++)
                    {
                        options.CancellationToken.ThrowIfCancellationRequested();
                        var doc = mergedDocuments[i];
                        publishMetadata?.Invoke(doc);
                        repository.Save(doc.Id, doc);
                    }
                }
                options.CancellationToken.ThrowIfCancellationRequested();
                options.CancellationToken.ThrowIfCancellationRequested();
            });
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new CatalogScanPublicationException(generationId, ex.Message);
        }

        // Merged entries already carry their scan or reconciled totals. Update the external ancestors.
        var changedParentIds = inserted.Select(static document => document.ParentId)
            .Concat(updated
                .Where(static pair => pair.Previous.Size != pair.Updated.Size ||
                                      pair.Previous.HasKnownSize != pair.Updated.HasKnownSize)
                .Select(static pair => pair.Updated.ParentId));
        var mergedIds = updated.Select(static pair => pair.Updated.Id).ToHashSet(StringComparer.Ordinal);
        CatalogSizeMaintenance.RecalculateAncestors(repository,
            changedParentIds.Where(parentId => parentId is not null && !mergedIds.Contains(parentId)));

        // Recorded only after every batch has been written, so a partial publication never leaves an undo
        // entry that claims to reverse more than it can. A refusal here means the snapshot was too large for
        // the bounded history: the documents stay in the catalog and the result says the import is not
        // undoable, which is the honest state rather than an Undo command bound to an older operation.
        var isUndoRecorded = false;
        if (undoHistory is not null && (inserted.Count > 0 || updated.Count > 0))
        {
            var action = new PublishScanAction(
                repository,
                inserted,
                updated,
                displayName: options.IsIncomplete ? "Publish Scan (Partial)" : null);
            isUndoRecorded = undoHistory.PushAction(action);
        }

        return new ScanPublishResult
        {
            GenerationId = generationId,
            RootDocumentId = mergedDocuments.FirstOrDefault()?.Id,
            PublishedDocumentsCount = mergedDocuments.Count,
            InsertedDocumentsCount = inserted.Count,
            UpdatedDocumentsCount = updated.Count,
            IsIncomplete = options.IsIncomplete,
            ErrorSummary = options.ErrorSummary,
            PublishedDocuments = mergedDocuments,
            IsUndoRecorded = isUndoRecorded
        };
    }

    private static IReadOnlyList<CatalogDocument> IncludeRetainedChildrenInTotals(
        IReadOnlyList<CatalogDocument> existing, IReadOnlyList<CatalogDocument> merged)
    {
        var mergedIds = merged.Select(document => document.Id).ToHashSet(StringComparer.Ordinal);
        var scannedContainers = merged
            .Where(document => document.ContentsState == CatalogContentsState.Known &&
                (document.Type is CatalogDocumentType.Folder or CatalogDocumentType.Media ||
                    (document.Type == CatalogDocumentType.File && document.ChildrenCount > 0)))
            .Select(document => document.Id).ToHashSet(StringComparer.Ordinal);
        var retained = existing.Where(document => !mergedIds.Contains(document.Id)).ToArray();
        var affectedParents = retained
            .Select(document => document.ParentId)
            .Where(parentId => parentId is not null && scannedContainers.Contains(parentId))
            .ToArray();
        if (affectedParents.Length == 0)
        {
            return merged;
        }

        var publishedTree = merged.Concat(retained).ToArray();
        var affectedContainers = CatalogSizeRecalculator.ResolveAncestorIds(publishedTree, affectedParents)
            .Where(scannedContainers.Contains).ToHashSet(StringComparer.Ordinal);
        var sizes = CatalogSizeRecalculator.Recalculate(publishedTree, affectedContainers)
            .ToDictionary(document => document.Id, StringComparer.Ordinal);
        var counts = publishedTree.ToLookup(document => document.ParentId, StringComparer.Ordinal);
        return merged.Select(document =>
        {
            if (!affectedContainers.Contains(document.Id))
            {
                return document;
            }

            var sized = sizes.GetValueOrDefault(document.Id, document);
            return sized.WithSize(sized.Size, sized.HasKnownSize, counts[sized.Id].LongCount());
        }).ToArray();
    }
}

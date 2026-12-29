using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Writing;
using Avalonia.Threading;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Exceptions;

using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.Database.Catalog.Properties;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    internal async Task UpsertCatalogItemAsync(OpenCatalogState catalog, int generation, string pluginId,
        IReadOnlySet<string>? secretNames, CatalogItem record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.Id);
        var repository = catalog.Repository ?? throw new CatalogSaveSourceChangedException();
        GuardLiveSourceCatalog(repository, generation);
        var sourceRecordId = record.Properties.GetValue<string>(KnownPropertyKeys.LiveSourceRecordId);
        var importsSourceRecord = sourceRecordId is not null &&
            (record.SourceFilePath is not null || record.Path is null || !record.Path.StartsWith('/'));
        var sourceFolderId = importsSourceRecord ? record.ParentId : record.Kind == CatalogItemKind.Folder ? record.Id : null;
        if (sourceFolderId is not null && DatabaseGate.Run(repository.Collection.Database,
                () => repository.Get(sourceFolderId)) is { Type: CatalogDocumentType.Folder } folder &&
            folder.Properties.GetValueOrDefault(CatalogItemProjection.SourceTypeProperty) is string sourceType &&
            (sourceRecordId is not null || record.Properties.Keys.SequenceEqual([KnownPropertyKeys.LiveSourceConfiguration])))
        {
            var physicalRoot = folder.Properties.GetValueOrDefault(LiveSourceRoot) as string;
            var source = new LiveCatalogRegistration(pluginId, folder.Id, sourceType,
                repository, generation, catalog, secretNames is null ? Enumerable.Empty<string>() : secretNames, physicalRoot);
            await UpsertLiveSourceRecordAsync(source, record, cancellationToken).ConfigureAwait(false);
            return;
        }

        await RunCatalogMutationAsync(() => CatalogTransactions.InBatch(repository.Collection.Database, () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            GuardLiveSourceCatalog(repository, generation);
            CatalogItemMutation.Upsert(repository, record, secretNames: secretNames);
        }), cancellationToken).ConfigureAwait(false);
        await RefreshCatalogMutationAsync(repository, generation).ConfigureAwait(false);
    }

    internal async Task<bool> DeleteCatalogItemAsync(OpenCatalogState catalog, int generation, string id,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var repository = catalog.Repository ?? throw new CatalogSaveSourceChangedException();
        var deleted = false;
        await RunCatalogMutationAsync(() => CatalogTransactions.InBatch(repository.Collection.Database, () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            GuardLiveSourceCatalog(repository, generation);
            var existing = repository.Get(id);
            if (existing is null) return;
            var removed = new CatalogEditSession(repository, null).DeleteEntry(id, null);
            foreach (var record in removed) captureMetadataQueue?.Remove(record.Id);
            CatalogSizeMaintenance.RecalculateAncestors(repository, [existing.ParentId]);
            deleted = true;
        }), cancellationToken).ConfigureAwait(false);
        if (deleted) await RefreshCatalogMutationAsync(repository, generation).ConfigureAwait(false);
        return deleted;
    }

    private static Task RunCatalogMutationAsync(Action mutation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Avalonia.Application.Current is not null && Dispatcher.UIThread.CheckAccess())
        {
            mutation();
            return Task.CompletedTask;
        }
        return Task.Run(mutation, cancellationToken);
    }

    private async Task RefreshCatalogMutationAsync(CatalogDocumentRepository repository, int generation)
    {
        if (CatalogTransactions.DeferUntilCommit(repository.Collection.Database,
                () => RefreshCatalogMutationAsync(repository, generation))) return;

        void Refresh()
        {
            if (openCatalogState?.Generation != generation || !ReferenceEquals(catalogRepository, repository)) return;
            MarkCatalogEdited(isUndoRecorded: false);
            RefreshTreeNodes();
            RefreshBrowserItemsForSelection(preserveViewport: true);
            openCatalogState.NotifyLiveSourceFoldersChanged();
        }
        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess()) Refresh();
        else await Dispatcher.UIThread.InvokeAsync(Refresh);
    }
}

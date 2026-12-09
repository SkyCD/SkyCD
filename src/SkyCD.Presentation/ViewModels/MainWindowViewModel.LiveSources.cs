using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Exceptions;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    private const string LiveSourceRoot = "skycd.live_source_root";
    private const string LiveSourceOwner = "skycd.live_source_owner";
    private const string LiveSourceRecordId = "skycd.live_source_record_id";

    internal async Task UpsertLiveSourceRecordAsync(LiveCatalogRegistration registration, CatalogRecord record,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.Id);
        ValidateSourceSegment(record.Name);
        if (record.Kind is not (CatalogRecordKind.File or CatalogRecordKind.Media) || record.Size < 0)
        {
            throw new SourceRecordImportException();
        }

        var repository = registration.Repository;
        var id = LiveRecordId(registration, record.Id);
        var metadataQueued = false;
        await Task.Run(() => DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            var folder = RequireLiveSourceFolder(registration);
            cancellationToken.ThrowIfCancellationRequested();
            var existing = repository.Get(id);
            if (existing is not null)
            {
                RequireOwnedLiveRecord(existing, registration, record.Id);
            }

            var properties = existing is null ? new PropertiesCollection() : new PropertiesCollection(existing.Properties);
            foreach (var (key, value) in record.Properties)
            {
                if (key.Equals("FullName", StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith("skycd.live_source_", StringComparison.OrdinalIgnoreCase) ||
                    InternetSourceRefreshSettings.IsCredentialStorageProperty(key) ||
                    CatalogPropertyProtection.IsEncrypted(value))
                {
                    continue;
                }

                properties[key] = value;
            }

            var size = record.Size;
            if (record.SourceFilePath is { } sourceFile)
            {
                var physicalPath = RequireLiveSourceFile(folder, sourceFile);
                properties["FullName"] = physicalPath;
                size = new FileInfo(physicalPath).Length;
            }

            properties[LiveSourceOwner] = registration.PluginId;
            properties[LiveSourceRecordId] = record.Id;
            repository.Save(id, new CatalogDocument
            {
                Id = id,
                Name = record.Name,
                ParentId = folder.Id,
                Size = size,
                Type = record.Kind == CatalogRecordKind.Media ? CatalogDocumentType.Media : CatalogDocumentType.File,
                Status = existing?.Status,
                UnresolvedAscdStatus = existing?.UnresolvedAscdStatus,
                Properties = properties
            });
            CatalogSizeMaintenance.RecalculateAncestors(repository, [folder.Id]);

            if (existing is null && captureMetadataQueue is { } queue &&
                OpenSiblingRepository<AppOptionsDocument, AppOptionsDocumentRepository>(repository)
                    ?.GetOrCreateAppOptions().IncludeMetadata == true)
            {
                queue.Enqueue(id, DateTimeOffset.UtcNow);
                metadataQueued = true;
            }
        }), cancellationToken).ConfigureAwait(false);

        await RefreshLiveSourceMutationAsync(registration, metadataQueued).ConfigureAwait(false);
    }

    internal async Task DeleteLiveSourceRecordAsync(LiveCatalogRegistration registration, string sourceRecordId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRecordId);
        var repository = registration.Repository;
        var id = LiveRecordId(registration, sourceRecordId);
        var deleted = false;
        await Task.Run(() => DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            var folder = RequireLiveSourceFolder(registration);
            cancellationToken.ThrowIfCancellationRequested();
            var existing = repository.Get(id);
            if (existing is null)
            {
                return;
            }

            RequireOwnedLiveRecord(existing, registration, sourceRecordId);
            deleted = repository.Delete(id);
            repository.InvalidateSnapshot();
            captureMetadataQueue?.Remove(id);
            CatalogSizeMaintenance.RecalculateAncestors(repository, [folder.Id]);
        }), cancellationToken).ConfigureAwait(false);

        if (deleted)
        {
            await RefreshLiveSourceMutationAsync(registration, metadataQueued: false).ConfigureAwait(false);
        }
    }

    private CatalogDocument RequireLiveSourceFolder(LiveCatalogRegistration registration)
    {
        if (!registration.IsCurrent || WritableSourceCatalogPath is null ||
            !ReferenceEquals(catalogRepository, registration.Repository) ||
            registration.Repository.Get(registration.FolderId) is not { Type: CatalogDocumentType.Folder } folder ||
            !Equals(folder.Properties.GetValueOrDefault(CatalogRecordProjection.SourceTypeProperty), registration.SourceType))
        {
            throw new InvalidCatalogMediaTokenException();
        }

        return folder;
    }

    private static void RequireOwnedLiveRecord(CatalogDocument document, LiveCatalogRegistration registration,
        string sourceRecordId)
    {
        if (document.ParentId != registration.FolderId ||
            document.Type is not (CatalogDocumentType.File or CatalogDocumentType.Media) ||
            !Equals(document.Properties.GetValueOrDefault(LiveSourceOwner), registration.PluginId) ||
            !Equals(document.Properties.GetValueOrDefault(LiveSourceRecordId), sourceRecordId))
        {
            throw new InvalidCatalogMediaTokenException();
        }
    }

    private static string LiveRecordId(LiveCatalogRegistration registration, string sourceRecordId) =>
        SourceRecordStableId("live", registration.PluginId, registration.FolderId, sourceRecordId);

    private static string RequireLiveSourceFile(CatalogDocument folder, string sourceFile)
    {
        if (folder.Properties.GetValueOrDefault(LiveSourceRoot) is not string root ||
            !Path.IsPathFullyQualified(root) || !Path.IsPathFullyQualified(sourceFile))
        {
            throw new SourceRecordImportException();
        }

        var fullPath = Path.GetFullPath(sourceFile);
        var relative = Path.GetRelativePath(Path.GetFullPath(root), fullPath);
        foreach (var segment in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            ValidateSourceSegment(segment);
        }

        ValidateSourcePhysicalPath(fullPath, directory: false);
        return fullPath;
    }

    private async Task RefreshLiveSourceMutationAsync(LiveCatalogRegistration registration, bool metadataQueued)
    {
        void Refresh()
        {
            if (!registration.IsCurrent || !ReferenceEquals(catalogRepository, registration.Repository))
            {
                return;
            }

            if (metadataQueued)
            {
                RequestCaptureMetadataExtraction();
            }

            RefreshTreeNodes();
            RefreshBrowserItemsForSelection(preserveViewport: true);
            MarkCatalogEdited(isUndoRecorded: false);
        }

        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            Refresh();
        }
        else
        {
            await Dispatcher.UIThread.InvokeAsync(Refresh);
        }
    }
}

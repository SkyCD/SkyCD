using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Exceptions;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    internal string? WritableSourceCatalogPath => IsCaptureCatalogOpen && hasRewritableFormat && !HasLockedCatalogProperties
        ? CurrentCatalogPath : null;

    private const string SourceFolderMarker = "skycd.source_folder";
    private const string SourceIdProperty = "skycd.source_id";
    private const string SourceRecordIdProperty = "skycd.source_record_id";
    private const string SourceRecordHashProperty = "skycd.source_record_hash";

    public async Task<IReadOnlyList<SourceFolderState>> ReadSourceFoldersAsync(string catalogPath,
        CancellationToken cancellationToken = default)
    {
        var repository = catalogRepository ?? throw new SourceRecordImportException();
        var folders = new List<SourceFolderState>();
        await Task.Run(() => DatabaseGate.Run(repository.Collection.Database, () =>
        {
            GuardSourceRecordCatalog(repository, catalogPath);
            foreach (var document in repository.GetAll())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (document.Type != CatalogDocumentType.Folder ||
                    document.Properties.GetValueOrDefault(SourceFolderMarker) as string != "true" ||
                    document.Properties.GetValueOrDefault(SourceIdProperty) is not string sourceId) continue;
                var properties = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (name, value) in document.Properties)
                {
                    if (!name.StartsWith("skycd.", StringComparison.Ordinal) ||
                        name is SourceFolderMarker or SourceIdProperty) continue;
                    var plaintext = CatalogPropertyProtection.Read(name, value);
                    if (CatalogPropertyProtection.IsEncrypted(plaintext)) throw new SourceRecordImportException();
                    if (plaintext is string text) properties.Add(name, text);
                }
                folders.Add(new SourceFolderState(sourceId, document.ParentId, document.Name, properties));
            }
        }), cancellationToken).ConfigureAwait(false);
        return folders;
    }

    public async Task SaveSourceFolderAsync(string catalogPath, SourceFolderState folder,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var repository = catalogRepository ?? throw new SourceRecordImportException();
        await Task.Run(() => DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            GuardSourceRecordCatalog(repository, catalogPath);
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(folder.SourceId) || folder.Properties is null)
                throw new SourceRecordImportException();
            ValidateSourceSegment(folder.Name);
            var id = SourceRecordStableId("source-folder", folder.SourceId);
            var existing = repository.Get(id);
            var parent = folder.CatalogParentId is null
                ? repository.GetRoots().FirstOrDefault(entry => DropDestination.IsContainer(entry.Type) && entry.Id != id)
                : repository.Get(folder.CatalogParentId);
            if (parent is null || !DropDestination.IsContainer(parent.Type) || parent.Id == id ||
                existing is not null && (existing.Type != CatalogDocumentType.Folder || existing.ParentId != parent.Id))
                throw new SourceRecordImportException();
            var properties = new PropertiesCollection();
            foreach (var (name, value) in folder.Properties)
            {
                if (!name.StartsWith("skycd.", StringComparison.Ordinal) ||
                    name is SourceFolderMarker or SourceIdProperty || value is null)
                    throw new SourceRecordImportException();
                properties[name] = value;
            }
            properties[SourceFolderMarker] = "true";
            properties[SourceIdProperty] = folder.SourceId;
            var document = existing is null
                ? new CatalogDocument { Id = id, ParentId = parent.Id, Name = folder.Name, Type = CatalogDocumentType.Folder, Properties = properties }
                : existing.WithProperties(properties);
            GuardSourceRecordCatalog(repository, catalogPath);
            cancellationToken.ThrowIfCancellationRequested();
            repository.Save(id, document);
        }), cancellationToken).ConfigureAwait(false);

        void Refresh()
        {
            DatabaseGate.Run(repository.Collection.Database, () =>
            {
                GuardSourceRecordCatalog(repository, catalogPath);
                RefreshTreeNodes();
                RefreshBrowserItemsForSelection(preserveViewport: true);
                MarkCatalogEdited(isUndoRecorded: false);
            });
        }
        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess()) Refresh();
        else await Dispatcher.UIThread.InvokeAsync(Refresh);
    }

    public async Task ImportSourceRecordsAsync(SourceRecordImport request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var repository = catalogRepository;
        if (repository is null) throw new SourceRecordImportException();
        var documents = new List<CatalogDocument>();
        var physicalEntries = new List<string>();
        await Task.Run(() => DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            GuardSourceRecordCatalog(repository, request.CatalogPath);
            if (string.IsNullOrWhiteSpace(request.SourceId) || request.Records is null ||
                !Path.IsPathFullyQualified(request.DestinationFolder)) throw new SourceRecordImportException();
            var destination = Path.GetFullPath(request.DestinationFolder);
            ValidateSourcePhysicalPath(destination, directory: true);
            var parent = repository.Get(SourceRecordStableId("source-folder", request.SourceId)) ??
                (request.CatalogParentId is null
                    ? repository.GetRoots().FirstOrDefault(entry => DropDestination.IsContainer(entry.Type))
                    : repository.Get(request.CatalogParentId));
            if (parent is null || !DropDestination.IsContainer(parent.Type)) throw new SourceRecordImportException();

            var planned = new Dictionary<string, CatalogDocument>(StringComparer.Ordinal);
            var recordIds = new HashSet<string>(StringComparer.Ordinal);
            var oldParents = new List<string?>();
            foreach (var record in request.Records)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (record is null || string.IsNullOrWhiteSpace(record.Id) || record.FolderSegments is null ||
                    record.Properties is null || !recordIds.Add(record.Id)) throw new SourceRecordImportException();
                ValidateSourceSegment(record.Name);
                foreach (var segment in record.FolderSegments) ValidateSourceSegment(segment);
                var properties = new PropertiesCollection();
                foreach (var property in record.Properties)
                {
                    if (property.Key is SourceIdProperty or SourceRecordIdProperty or SourceRecordHashProperty)
                        continue;
                    if ((SourceRecordMetadataKeys.Contains(property.Key) ||
                        property.Key.StartsWith("skycd.", StringComparison.Ordinal)) && property.Value is not null &&
                        !CatalogPropertyProtection.IsEncrypted(property.Value))
                        properties[property.Key] = property.Value;
                }
                string? filePath = null;
                long size = 0;
                if (record.FilePath is not null)
                {
                    if (!Path.IsPathFullyQualified(record.FilePath)) throw new SourceRecordImportException();
                    var path = Path.GetFullPath(record.FilePath);
                    var relative = Path.GetRelativePath(destination, path);
                    foreach (var segment in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                        ValidateSourceSegment(segment);
                    ValidateSourcePhysicalPath(path, directory: false);
                    size = new FileInfo(path).Length;
                    filePath = path;
                }
                // Length-prefixed components and separate sections make the fingerprint unambiguous.
                // Only source data participates: never local sizes or mutable catalog state.
                var hash = SourceRecordStableId(record.Name,
                    SourceRecordStableId(record.FolderSegments.ToArray()), filePath ?? string.Empty,
                    SourceRecordStableId(properties.OrderBy(property => property.Key, StringComparer.Ordinal)
                        .SelectMany(property => new[] { property.Key, (string)property.Value! }).ToArray()));
                var id = SourceRecordStableId("record", request.SourceId, record.Id);
                var existing = repository.Get(id);
                if (existing is not null)
                {
                    if (existing.Type != CatalogDocumentType.File ||
                        existing.Properties.GetValueOrDefault(SourceIdProperty) as string != request.SourceId ||
                        existing.Properties.GetValueOrDefault(SourceRecordIdProperty) as string != record.Id)
                        throw new SourceRecordImportException();
                    if (existing.Properties.GetValueOrDefault(SourceRecordHashProperty) as string == hash) continue;
                }
                // Pre-fingerprint drafts are refreshed once, but only after their ownership is verified.
                properties[SourceIdProperty] = request.SourceId;
                properties[SourceRecordIdProperty] = record.Id;
                properties[SourceRecordHashProperty] = hash;
                var folderId = parent.Id;
                foreach (var segment in record.FolderSegments)
                {
                    var stableId = SourceRecordStableId("folder", request.SourceId, folderId, segment);
                    var folder = repository.Get(stableId) ?? planned.GetValueOrDefault(stableId) ??
                        repository.GetChildrenOf(folderId).FirstOrDefault(entry =>
                            entry.Type == CatalogDocumentType.Folder && entry.Name == segment) ??
                        planned.Values.FirstOrDefault(entry => entry.Type == CatalogDocumentType.Folder &&
                            entry.ParentId == folderId && entry.Name == segment);
                    if (folder is not null && (folder.Type != CatalogDocumentType.Folder ||
                        folder.ParentId != folderId || folder.Name != segment))
                        throw new SourceRecordImportException();
                    if (folder is null)
                    {
                        folder = new CatalogDocument
                        {
                            Id = stableId,
                            ParentId = folderId,
                            Name = segment,
                            Type = CatalogDocumentType.Folder
                        };
                        folder.Properties["skycd.source_id"] = request.SourceId;
                        planned.Add(stableId, folder);
                    }
                    folderId = folder.Id;
                }
                var merged = existing is null ? new PropertiesCollection() : new PropertiesCollection(existing.Properties);
                foreach (var property in properties) merged[property.Key] = property.Value;
                if (filePath is null) merged.Remove("FullName");
                else merged["FullName"] = filePath;
                planned.Add(id, new CatalogDocument
                {
                    Id = id,
                    ParentId = folderId,
                    Name = record.Name,
                    Size = size,
                    Type = CatalogDocumentType.File,
                    Status = existing?.Status,
                    UnresolvedAscdStatus = existing?.UnresolvedAscdStatus,
                    ContentsState = existing?.ContentsState ?? CatalogContentsState.Known,
                    ChildrenCount = existing?.ChildrenCount ?? 0,
                    Properties = merged
                });
                oldParents.Add(existing?.ParentId);
                if (filePath is not null && (existing is null || existing.Size != size ||
                    existing.Properties.GetValueOrDefault("FullName") as string != filePath)) physicalEntries.Add(id);
            }

            GuardSourceRecordCatalog(repository, request.CatalogPath);
            cancellationToken.ThrowIfCancellationRequested();
            documents.AddRange(planned.Values);
            foreach (var document in documents) repository.Save(document.Id, document);
            CatalogSizeMaintenance.RecalculateAncestors(repository, oldParents.Concat(documents.Select(document => document.ParentId)));
        }), cancellationToken).ConfigureAwait(false);

        void Refresh()
        {
            DatabaseGate.Run(repository.Collection.Database, () =>
            {
                GuardSourceRecordCatalog(repository, request.CatalogPath);
                if (documents.Count == 0) return;
                EnqueueCapturedEntries(physicalEntries);
                RefreshTreeNodes();
                RefreshBrowserItemsForSelection(preserveViewport: true);
                MarkCatalogEdited(isUndoRecorded: false);
            });
        }
        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess()) Refresh();
        else await Dispatcher.UIThread.InvokeAsync(Refresh);
    }

    private void GuardSourceRecordCatalog(CatalogDocumentRepository repository, string expectedPath)
    {
        if (!ReferenceEquals(catalogRepository, repository) || !IsCaptureCatalogOpen || !hasRewritableFormat || HasLockedCatalogProperties ||
            string.IsNullOrWhiteSpace(expectedPath) || !string.Equals(CurrentCatalogPath, expectedPath, StringComparison.Ordinal))
            throw new SourceRecordImportException();
    }

    private static readonly HashSet<string> SourceRecordMetadataKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Title", "Description", "Author", "Artist", "Album", "Genre", "Year", "Publisher"
    };

    private static string SourceRecordStableId(params string[] components) =>
        "source-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Concat(components.Select(value => $"{value.Length}:{value}"))))).ToLowerInvariant();

    private static void ValidateSourceSegment(string segment)
    {
        if (string.IsNullOrWhiteSpace(segment) || segment is "." or ".." ||
            segment.EndsWith('.') || segment.EndsWith(' ') ||
            segment.Any(character => char.IsControl(character) || "<>:\"/\\|?*".Contains(character)))
            throw new SourceRecordImportException();
        var stem = segment.Split('.')[0].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                stem.StartsWith("LPT", StringComparison.Ordinal)) && "123456789¹²³".Contains(stem[3])))
            throw new SourceRecordImportException();
    }

    private static void ValidateSourcePhysicalPath(string path, bool directory)
    {
        if (directory ? !Directory.Exists(path) : !File.Exists(path)) throw new SourceRecordImportException();
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new SourceRecordImportException();
        }
    }
}

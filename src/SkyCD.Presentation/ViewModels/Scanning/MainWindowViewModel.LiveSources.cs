using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using SkyCD.Core.Catalog;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Threading;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Exceptions;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Models;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    internal const string LiveSourceRoot = "skycd.live_source_root";
    internal const string LiveSourceOwner = "skycd.live_source_owner";
    private const string LiveSourceRecordId = "skycd.live_source_record_id";

    public event Action<string>? LiveSourceDestinationRequested;

    [RelayCommand]
    private void ChangeLiveSourceDestination(string id) => LiveSourceDestinationRequested?.Invoke(id);

    internal static bool HasLiveSourceDestination(CatalogDocument folder) =>
        folder.Type == CatalogDocumentType.Folder &&
        folder.Properties.GetValueOrDefault(CatalogItemProjection.SourceTypeProperty) is string &&
        folder.Properties.GetValueOrDefault(LiveSourceRoot) is string;

    internal async Task ChangeLiveSourceDestinationAsync(string folderId, string destination, int generation,
        CancellationToken cancellationToken)
    {
        if (!Path.IsPathFullyQualified(destination) || catalogRepository is not { } repository ||
            !CanWriteLiveSources(repository))
        {
            throw new SourceRecordImportException();
        }

        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        var changed = false;
        await Task.Run(() => DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            GuardLiveSourceCatalog(repository, generation);
            cancellationToken.ThrowIfCancellationRequested();
            if (repository.Get(folderId) is not { } folder || !HasLiveSourceDestination(folder))
            {
                throw new SourceRecordImportException();
            }

            ValidateSourcePhysicalPath(path, directory: true);
            if (Equals(folder.Properties.GetValueOrDefault(LiveSourceRoot), path))
            {
                return;
            }

            var properties = new PropertiesCollection(folder.Properties) { [LiveSourceRoot] = path };
            repository.Save(folder.Id, folder.WithProperties(properties));
            changed = true;
        }), cancellationToken);

        if (changed && openCatalogState?.Generation == generation && ReferenceEquals(catalogRepository, repository))
        {
            MarkCatalogEdited(isUndoRecorded: false);
            RefreshBrowserItemsForSelection(preserveViewport: true);
            RefreshFeatureContextMenus();
            openCatalogState.NotifyLiveSourceFoldersChanged();
        }
    }

    internal async Task CreateLiveSourceFolderAsync(int generation, string? parentId, string name,
        string folderType, Type configurationModelType, IReadOnlyDictionary<string, string?> settings, IReadOnlySet<string> secretProperties, string? physicalRoot,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderType);
        ValidateSourceSegment(name);
        var repository = catalogRepository ?? throw new SourceRecordImportException();
        var properties = new PropertiesCollection();
        var configuration = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["isEnabled"] = true
        };
        var modelProperties = JsonSerializerOptions.Web.GetTypeInfo(configurationModelType).Properties
            .ToDictionary(property => property.Name, property => property.PropertyType, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in settings)
        {
            if (string.IsNullOrWhiteSpace(key) ||
                key.StartsWith("skycd.live_source_", StringComparison.OrdinalIgnoreCase) ||
                InternetSourceRefreshSettings.IsCredentialStorageProperty(key) ||
                CatalogPropertyProtection.IsEncrypted(value))
            {
                throw new SourceRecordImportException();
            }

            var propertyType = modelProperties.GetValueOrDefault(key);
            propertyType = propertyType is null ? null : Nullable.GetUnderlyingType(propertyType) ?? propertyType;
            if (value is null && key != "isEnabled")
            {
                continue;
            }

            if (propertyType == typeof(bool))
            {
                if (!bool.TryParse(value, out var boolean))
                {
                    throw new SourceRecordImportException();
                }

                configuration[key] = boolean;
            }
            else if (propertyType?.IsEnum == true)
            {
                if (!Enum.TryParse(propertyType, value, ignoreCase: true, out var enumValue))
                {
                    throw new SourceRecordImportException();
                }

                configuration[key] = enumValue;
            }
            else if (propertyType is not null && JsonSerializerOptions.Web.GetTypeInfo(propertyType).Kind is
                     JsonTypeInfoKind.Object or JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary)
            {
                try
                {
                    configuration[key] = JsonSerializer.Deserialize(value!, propertyType, JsonSerializerOptions.Web);
                }
                catch (JsonException)
                {
                    throw new SourceRecordImportException();
                }
            }
            else
            {
                configuration[key] = value;
            }
        }

        var model = CatalogItemProjection.ReadSourceConfiguration(configuration, configurationModelType);
        await CreateLiveSourceFolderCoreAsync(generation, parentId, name, folderType, model, secretProperties, physicalRoot, cancellationToken);
    }

    internal Task CreateLiveSourceFolderAsync(int generation, string? parentId, string name, string folderType,
        Type configurationModelType, ILiveSourceConfigurationModel settings, IReadOnlySet<string> secretProperties,
        string? physicalRoot, CancellationToken cancellationToken)
    {
        if (settings is null || !configurationModelType.IsInstanceOfType(settings)) throw new SourceRecordImportException();
        var serialized = JsonSerializer.SerializeToElement(settings, configurationModelType, JsonSerializerOptions.Web);
        foreach (var property in serialized.EnumerateObject())
        {
            if (property.Name.StartsWith("skycd.live_source_", StringComparison.OrdinalIgnoreCase) ||
                InternetSourceRefreshSettings.IsCredentialStorageProperty(property.Name) || CatalogPropertyProtection.IsEncrypted(property.Value))
                throw new SourceRecordImportException();
        }
        return CreateLiveSourceFolderCoreAsync(generation, parentId, name, folderType, settings, secretProperties, physicalRoot, cancellationToken);
    }

    private async Task CreateLiveSourceFolderCoreAsync(int generation, string? parentId, string name,
        string folderType, object model, IReadOnlySet<string> secretProperties, string? physicalRoot, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderType);
        ValidateSourceSegment(name);
        var repository = catalogRepository ?? throw new SourceRecordImportException();
        var properties = new PropertiesCollection();
        if (physicalRoot is not null)
        {
            if (!Path.IsPathFullyQualified(physicalRoot))
            {
                throw new SourceRecordImportException();
            }

            properties[LiveSourceRoot] = Path.GetFullPath(physicalRoot);
            properties[KnownPropertyKeys.Icon] = CatalogDocument.CaptureFolderIconGlyph;
        }

        properties[KnownPropertyKeys.LiveSourceConfiguration] = CatalogPropertyProtection.ProtectObject(
            KnownPropertyKeys.LiveSourceConfiguration, model, secretProperties);
        properties[CatalogItemProjection.SourceTypeProperty] = folderType;
        var id = Guid.NewGuid().ToString("N");
        await Task.Run(() => DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            GuardLiveSourceCatalog(repository, generation);
            cancellationToken.ThrowIfCancellationRequested();
            if (parentId is not null && (repository.Get(parentId) is not { } parent ||
                                         !DropDestination.IsContainer(parent.Type)))
            {
                throw new SourceRecordImportException();
            }

            repository.Save(id, new CatalogDocument
            {
                Id = id,
                Name = name,
                ParentId = parentId,
                Type = CatalogDocumentType.Folder,
                Properties = properties
            });
        }), cancellationToken).ConfigureAwait(false);

        void Refresh()
        {
            if (ReferenceEquals(repository, catalogRepository))
            {
                RefreshTreeNodes();
                RefreshBrowserItemsForSelection(preserveViewport: true);
                MarkCatalogEdited(isUndoRecorded: false);
            }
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

    internal async Task UpsertLiveSourceRecordAsync(LiveCatalogRegistration registration, CatalogItem record,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.Id);
        if (record.Kind == CatalogItemKind.Folder && record.Id == registration.FolderId)
        {
            if (record.Properties.Keys.Any(key => key != KnownPropertyKeys.LiveSourceConfiguration))
            {
                throw new SourceRecordImportException();
            }

            await UpdateLiveSourceFolderPropertiesAsync(registration, CatalogItemProjection.ReadSourceConfigurationFields(record.Properties.GetValueOrDefault(KnownPropertyKeys.LiveSourceConfiguration)), cancellationToken).ConfigureAwait(false);
            return;
        }

        var catalogDirectories = record.SourceFilePath is null && record.Path is { } path
            ? ReadLiveSourceCatalogDirectories(path, record.Name)
            : null;
        if (catalogDirectories is null)
        {
            ValidateSourceSegment(record.Name);
        }
        if (record.Kind is not (CatalogItemKind.File or CatalogItemKind.Media) || record.Size < 0)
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
                if (key.Equals(KnownPropertyKeys.FullName, StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith("skycd.live_source_", StringComparison.OrdinalIgnoreCase) ||
                    InternetSourceRefreshSettings.IsCredentialStorageProperty(key) ||
                    CatalogPropertyProtection.IsEncrypted(value))
                {
                    continue;
                }

                properties[key] = ProtectLiveSourceProperty(registration, key, value);
            }

            var size = record.Size;
            var parentId = existing?.ParentId ?? folder.Id;
            if (record.SourceFilePath is { } sourceFile)
            {
                var (physicalPath, segments) = RequireLiveSourceFile(folder, sourceFile);
                parentId = EnsureLiveSourceDirectories(registration, segments);
                properties[KnownPropertyKeys.FullName] = physicalPath;
                size = new FileInfo(physicalPath).Length;
            }
            else if (catalogDirectories is not null)
            {
                parentId = EnsureLiveSourceDirectories(registration, catalogDirectories);
            }

            properties[LiveSourceOwner] = registration.PluginId;
            properties[LiveSourceRecordId] = record.Id;
            repository.Save(id, new CatalogDocument
            {
                Id = id,
                Name = record.Name,
                ParentId = parentId,
                Size = size,
                Type = record.Kind == CatalogItemKind.Media ? CatalogDocumentType.Media : CatalogDocumentType.File,
                Status = existing?.Status,
                UnresolvedAscdStatus = existing?.UnresolvedAscdStatus,
                Properties = properties
            });
            CatalogSizeMaintenance.RecalculateAncestors(repository, [parentId, existing?.ParentId]);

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

    private async Task UpdateLiveSourceFolderPropertiesAsync(LiveCatalogRegistration registration,
        IReadOnlyDictionary<string, object?> settings, CancellationToken cancellationToken)
    {
        var repository = registration.Repository;
        await Task.Run(() => DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            var folder = RequireLiveSourceFolder(registration);
            cancellationToken.ThrowIfCancellationRequested();
            var properties = new PropertiesCollection(folder.Properties);
            var configuration = new Dictionary<string, object?>(CatalogItemProjection.ReadSourceConfigurationFields(folder), StringComparer.Ordinal);
            foreach (var (key, value) in settings)
            {
                if (key == "isEnabled")
                {
                    if (value is not bool)
                    {
                        throw new SourceRecordImportException();
                    }
                }
                else if (string.IsNullOrWhiteSpace(key) ||
                    key.StartsWith("skycd.live_source_", StringComparison.OrdinalIgnoreCase) ||
                    InternetSourceRefreshSettings.IsCredentialStorageProperty(key) ||
                    CatalogPropertyProtection.IsEncrypted(value))
                {
                    throw new SourceRecordImportException();
                }

                if (value is null)
                {
                    configuration.Remove(key);
                }
                else
                {
                    configuration[key] = value;
                }
            }

            properties[KnownPropertyKeys.LiveSourceConfiguration] = CatalogPropertyProtection.ProtectObject(
                KnownPropertyKeys.LiveSourceConfiguration, configuration, registration.SecretProperties);
            repository.Save(folder.Id, folder.WithProperties(properties));
        }), cancellationToken).ConfigureAwait(false);

        await RefreshLiveSourceMutationAsync(registration, metadataQueued: false).ConfigureAwait(false);
        if (settings.ContainsKey("isEnabled"))
        {
            openCatalogState?.NotifyLiveSourceFoldersChanged();
        }
    }

    private static object? ProtectLiveSourceProperty(LiveCatalogRegistration registration, string key, object? value) =>
        registration.SecretProperties.Contains(key)
            ? value switch
            {
                string secret => CatalogPropertyProtection.Protect(key, secret),
                null => null,
                _ => throw new SourceRecordImportException()
            }
            : value;

    internal async Task DeleteLiveSourceRecordAsync(LiveCatalogRegistration registration, string sourceRecordId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRecordId);
        var repository = registration.Repository;
        var id = LiveRecordId(registration, sourceRecordId);
        var deleted = false;
        await Task.Run(() => DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            RequireLiveSourceFolder(registration);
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
            CatalogSizeMaintenance.RecalculateAncestors(repository, [existing.ParentId]);
        }), cancellationToken).ConfigureAwait(false);

        if (deleted)
        {
            await RefreshLiveSourceMutationAsync(registration, metadataQueued: false).ConfigureAwait(false);
        }
    }

    private CatalogDocument RequireLiveSourceFolder(LiveCatalogRegistration registration)
    {
        if (!registration.IsCurrent || !CanWriteLiveSources(registration.Repository) ||
            registration.Repository.Get(registration.FolderId) is not { Type: CatalogDocumentType.Folder } folder ||
            registration.SourceKind == LiveSourceType.SourceFactory && !IsLiveSourceEnabled(folder) ||
            !Equals(folder.Properties.GetValueOrDefault(CatalogItemProjection.SourceTypeProperty), registration.SourceType) ||
            !Equals(folder.Properties.GetValueOrDefault(LiveSourceRoot), registration.PhysicalRoot))
        {
            throw new InvalidCatalogMediaTokenException();
        }

        return folder;
    }

    private static void RequireOwnedLiveRecord(CatalogDocument document, LiveCatalogRegistration registration,
        string sourceRecordId)
    {
        if (!IsWithinLiveSource(registration, document.ParentId) ||
            document.Type is not (CatalogDocumentType.File or CatalogDocumentType.Media) ||
            !Equals(document.Properties.GetValueOrDefault(LiveSourceOwner), registration.PluginId) ||
            !Equals(document.Properties.GetValueOrDefault(LiveSourceRecordId), sourceRecordId))
        {
            throw new InvalidCatalogMediaTokenException();
        }
    }

    internal static string RequireLiveTransferPath(CatalogDocument document, LiveCatalogRegistration registration)
    {
        if (document.Type != CatalogDocumentType.File ||
            document.Properties.GetValueOrDefault(LiveSourceRecordId) is not string path ||
            !path.StartsWith('/') || path.Any(char.IsControl) ||
            !string.Equals(LiveRecordId(registration, path), document.Id, StringComparison.Ordinal))
        {
            throw new InvalidCatalogMediaTokenException();
        }

        RequireOwnedLiveRecord(document, registration, path);
        return path;
    }

    private static string LiveRecordId(LiveCatalogRegistration registration, string sourceRecordId) =>
        SourceRecordStableId("live", registration.PluginId, registration.FolderId, sourceRecordId);

    private static string[] ReadLiveSourceCatalogDirectories(string path, string name)
    {
        // A virtual path is relative to the registered folder. Its segments never address the filesystem.
        var segments = path.Split('/');
        if (!string.Equals(segments[^1], name, StringComparison.Ordinal))
        {
            throw new SourceRecordImportException();
        }

        foreach (var segment in segments)
        {
            if (string.IsNullOrEmpty(segment) || segment is "." or ".." || segment.Any(char.IsControl))
            {
                throw new SourceRecordImportException();
            }
        }

        return segments[..^1];
    }

    private static bool IsWithinLiveSource(LiveCatalogRegistration registration, string? parentId)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (parentId is not null && parentId != registration.FolderId)
        {
            if (!visited.Add(parentId) || registration.Repository.Get(parentId) is not { Type: CatalogDocumentType.Folder } parent ||
                !Equals(parent.Properties.GetValueOrDefault(LiveSourceOwner), registration.PluginId) ||
                !Equals(parent.Properties.GetValueOrDefault(LiveSourceRoot), registration.FolderId))
            {
                return false;
            }

            parentId = parent.ParentId;
        }

        return parentId == registration.FolderId;
    }

    private static string EnsureLiveSourceDirectories(LiveCatalogRegistration registration, ReadOnlySpan<string> segments)
    {
        var parentId = registration.FolderId;
        foreach (var segment in segments)
        {
            var id = SourceRecordStableId("live-directory", registration.PluginId, registration.FolderId, parentId, segment);
            if (registration.Repository.Get(id) is { } existing)
            {
                if (existing.Type != CatalogDocumentType.Folder || existing.ParentId != parentId ||
                    !Equals(existing.Properties.GetValueOrDefault(LiveSourceOwner), registration.PluginId) ||
                    !Equals(existing.Properties.GetValueOrDefault(LiveSourceRoot), registration.FolderId))
                {
                    throw new InvalidCatalogMediaTokenException();
                }
            }
            else
            {
                registration.Repository.Save(id, new CatalogDocument
                {
                    Id = id,
                    Name = segment,
                    ParentId = parentId,
                    Type = CatalogDocumentType.Folder,
                    Properties = new PropertiesCollection
                    {
                        [LiveSourceOwner] = registration.PluginId,
                        [LiveSourceRoot] = registration.FolderId
                    }
                });
            }

            parentId = id;
        }

        return parentId;
    }

    private static (string Path, string[] Directories) RequireLiveSourceFile(CatalogDocument folder, string sourceFile)
    {
        if (folder.Properties.GetValueOrDefault(LiveSourceRoot) is not string root ||
            !Path.IsPathFullyQualified(root) || !Path.IsPathFullyQualified(sourceFile))
        {
            throw new SourceRecordImportException();
        }

        var fullPath = Path.GetFullPath(sourceFile);
        var relative = Path.GetRelativePath(Path.GetFullPath(root), fullPath);
        var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (var segment in segments)
        {
            ValidateSourceSegment(segment);
        }

        ValidateSourcePhysicalPath(fullPath, directory: false);
        return (fullPath, segments[..^1]);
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

    internal Action<CatalogDocument, PropertiesCollection>? CapturePropertiesTabUndoRecorder(CatalogDocumentRepository repository, int generation)
    {
        if (openCatalogState?.Generation != generation || !ReferenceEquals(catalogRepository, repository) ||
            UndoManager is not { } undo || undo.History.ScopedTransaction is not { } transaction)
        {
            return null;
        }

        return (document, previous) => undo.RecordPropertyChanges(document, previous, transaction);
    }

    internal void RefreshAfterPluginItemPropertyEdit(CatalogDocumentRepository repository, int generation)
    {
        if (openCatalogState?.Generation == generation && ReferenceEquals(catalogRepository, repository))
        {
            MarkCatalogEdited(isUndoRecorded: false);
            RefreshBrowserItemsForSelection(preserveViewport: true);
        }
    }

    internal bool CanWriteLiveSources(CatalogDocumentRepository repository) =>
        ReferenceEquals(catalogRepository, repository) && IsCaptureCatalogOpen &&
        hasRewritableFormat && !HasLockedCatalogProperties;

    private void GuardLiveSourceCatalog(CatalogDocumentRepository repository, int generation)
    {
        if (!CanWriteLiveSources(repository) || openCatalogState is not { } state || state.Generation != generation ||
            !ReferenceEquals(state.Repository, repository))
        {
            throw new SourceRecordImportException();
        }
    }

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

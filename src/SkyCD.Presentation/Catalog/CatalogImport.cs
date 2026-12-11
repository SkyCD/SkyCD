using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.FileFormats;
using SkyCD.Presentation.Locations;
using SkyCD.UI.Localization;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.Presentation.Catalog;

internal static class CatalogImport
{
    internal static IReadOnlyList<CatalogDocument> ReplaceContents(RepositoryManager repositories,
        object? payload, string formatId, Action reportPropertyFallback, IProgress<int>? progress = null,
        CancellationToken cancellationToken = default,
        Action<IReadOnlyList<CatalogDocument>>? beforeReplace = null, Action? afterCommit = null)
    {
        var statuses = formatId.Equals("legacy-ascd", StringComparison.OrdinalIgnoreCase)
            ? ((StatusVariantDocumentRepository)repositories.For<StatusVariantDocument>()).GetOrdered()
            : null;
        var entries = ExtractCatalogEntriesForFormat(payload, formatId, reportPropertyFallback, statuses);
        beforeReplace?.Invoke(entries);
        var tags = ExtractTagDefinitions(payload);
        var locations = CatalogLocationDefinitionRestoreService.Extract(payload);
        var catalog = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        var locationRepository = (LocationDocumentRepository)repositories.For<LocationDocument>();
        var tagRepository = (TagDocumentRepository)repositories.For<TagDocument>();
        var database = catalog.Collection.Database;
        DatabaseGate.Run(database, () =>
        {
            try
            {
                DatabaseGate.InBatch(database, () =>
                {
                    if (locations is not null)
                    {
                        CatalogLocationDefinitionRestoreService.Replace(locationRepository, locations);
                    }

                    var locationService = new CatalogLocationService(catalog, locationRepository);
                    var sourceLocationIds = locations?.Select(static location => location.Id).ToHashSet(StringComparer.Ordinal);
                    foreach (var entry in entries)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        locationService.BindImportedLocation(entry, sourceLocationIds);
                    }

                    CatalogRecordReplacement.WriteInBatch(catalog, entries, cancellationToken, progress);
                    CatalogTagDefinitionRestoreService.Replace(tagRepository, tags);
                    cancellationToken.ThrowIfCancellationRequested();
                });
                afterCommit?.Invoke();
            }
            finally
            {
                catalog.InvalidateSnapshot();
            }
        });
        return entries;
    }

    internal static IReadOnlyList<CatalogDocument> ExtractCatalogEntries(object? payload) =>
        ExtractCatalogEntriesCore(payload, reportPropertyFallback: null);

    internal static IReadOnlyList<CatalogDocument> ExtractCatalogEntriesForFormat(
        object? payload, string formatId, Action reportPropertyFallback,
        IReadOnlyList<StatusVariantDocument>? statusVariants = null)
    {
        if (formatId.Equals("skycd-json", StringComparison.OrdinalIgnoreCase))
        {
            return EnsureNativeRoot(ExtractCatalogEntriesCore(payload, reportPropertyFallback, nativeJson: true));
        }

        if (payload is CatalogFileImport pathImport && LegacyPathCaseCollisions.SupportsFormat(formatId))
        {
            return BuildEntriesFromPaths(pathImport.Records.Where(record => !string.IsNullOrWhiteSpace(record.Path))
                .Select(record => CreatePathEntry(record.Path!, record.Size, record.Kind == CatalogRecordKind.Folder,
                    record.Properties.TryGetValue("icon", out var icon) ? icon as string : null)).ToArray());
        }

        var isAscd = formatId.Equals("legacy-ascd", StringComparison.OrdinalIgnoreCase);
        var entries = ExtractCatalogEntriesCore(payload, isAscd ? reportPropertyFallback : null, wrapStructuredRoots: !isAscd);
        if (isAscd)
        {
            var variants = (statusVariants ?? [])
                .ToLookup(status => status.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                var name = entry.Status;
                entry.Properties.TryGetValue("StatusName", out var propertyName);
                if (name is null && entry.Properties.ContainsKey("StatusIconGlyph"))
                {
                    name = propertyName as string;
                }

                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var local = variants[name].FirstOrDefault();
                MainWindowViewModel.ApplyStatusMetadata(entry, local);
                if (propertyName is not null && !string.Equals(propertyName as string, name, StringComparison.OrdinalIgnoreCase))
                {
                    entry.Properties["StatusName"] = propertyName;
                }

                entry.UnresolvedAscdStatus = local is null ? name : null;
            }
        }

        return isAscd ? EnsureNativeRoot(entries) : entries;
    }

    private static IReadOnlyList<CatalogDocument> EnsureNativeRoot(IReadOnlyList<CatalogDocument> entries)
    {
        var root = entries.FirstOrDefault(entry => entry.Id == "library" && entry.ParentId is null &&
            entry.Type == CatalogDocumentType.Folder);
        if (root is null)
        {
            return WrapImportedRoots(entries);
        }

        return entries.Select(entry => entry != root && entry.ParentId is null
            ? CopyImportedDocument(entry, entry.Id, root.Id, entry.ChildrenCount)
            : entry).ToArray();
    }

    private static IReadOnlyList<CatalogDocument> WrapImportedRoots(IReadOnlyList<CatalogDocument> entries)
    {
        if (!entries.Any(entry => entry.ParentId is null))
        {
            return entries;
        }

        const string rootId = "library";
        var ids = entries.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
        string? remappedId = null;
        if (ids.Contains(rootId))
        {
            do
            {
                remappedId = $"import-{Guid.NewGuid():N}";
            } while (ids.Contains(remappedId));
        }

        var root = new CatalogDocument
        {
            Id = rootId,
            Name = "Library",
            Type = CatalogDocumentType.Folder
        };
        return new[] { root }.Concat(entries.Select(entry =>
        {
            var id = entry.Id == rootId ? remappedId! : entry.Id;
            var parentId = entry.ParentId is null ? rootId :
                entry.ParentId == rootId && remappedId is not null ? remappedId : entry.ParentId;
            return id == entry.Id && parentId == entry.ParentId
                ? entry : CopyImportedDocument(entry, id, parentId, entry.ChildrenCount);
        })).ToArray();
    }

    private static IReadOnlyList<CatalogDocument> ExtractCatalogEntriesCore(
        object? payload, Action? reportPropertyFallback, bool nativeJson = false, bool wrapStructuredRoots = false)
    {
        if (payload is CatalogFileImport import)
        {
            var decoded = import.Records.Select(BuildFileImportRow).ToArray();
            return BuildEntriesFromRows(decoded, reportPropertyFallback, nativeJson, wrapStructuredRoots);
        }

        if (TryExtractRows(payload, out var rows))
        {
            return BuildEntriesFromRows(rows, reportPropertyFallback, nativeJson, wrapStructuredRoots);
        }

        if (TryExtractPathEntries(payload, out var pathEntries))
        {
            return BuildEntriesFromPaths(pathEntries);
        }

        throw new InvalidCatalogPayloadException();
    }

    private static Dictionary<string, object?> BuildFileImportRow(CatalogRecord record)
    {
        var properties = record.Properties.ToDictionary(
            property => property.Key,
            property => property.Value is JsonElement element ? element : JsonSerializer.SerializeToElement(property.Value),
            StringComparer.Ordinal);
        if (record.SourceType is not null)
        {
            properties[CatalogRecordProjection.SourceTypeProperty] = JsonSerializer.SerializeToElement(record.SourceType);
        }

        return new Dictionary<string, object?>
        {
            ["id"] = record.Id,
            ["name"] = record.Name,
            ["parentId"] = record.ParentId,
            ["type"] = record.Kind.ToString(),
            ["kind"] = record.Kind.ToString(),
            ["fullPath"] = record.Path,
            ["size"] = record.Size,
            ["childrenCount"] = record.ChildrenCount,
            ["contentsState"] = record.ContentsState.ToString(),
            ["status"] = record.Status ?? record.UnresolvedStatusName,
            ["properties"] = properties
        };
    }

    internal static IReadOnlyList<TagDocument> ExtractTagDefinitions(object? payload)
    {
        if (!CatalogPayloadMetadata.TryGetValue(payload, CatalogScopeDataService.TagDefinitionsName, out var definitions))
        {
            return [];
        }

        if (definitions.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidCatalogPayloadException();
        }

        var tags = new List<TagDocument>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var definition in definitions.EnumerateArray())
        {
            if (definition.ValueKind != JsonValueKind.Object ||
                !definition.TryGetProperty("id", out var idElement) || idElement.ValueKind != JsonValueKind.String ||
                !definition.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String)
            {
                throw new InvalidCatalogPayloadException();
            }

            var id = idElement.GetString();
            var name = nameElement.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || !ids.Add(id) || !names.Add(name))
            {
                throw new InvalidCatalogPayloadException();
            }

            tags.Add(new TagDocument { Id = id, Name = name });
        }

        return tags;
    }

    private static bool TryExtractRows(object? payload, out IReadOnlyList<Dictionary<string, object?>> rows)
    {
        if (payload is JsonElement json)
        {
            if (json.ValueKind == JsonValueKind.Object)
            {
                if (json.TryGetProperty("nodes", out var nodes)) json = nodes;
                else if (json.TryGetProperty("items", out var items)) json = items;
            }
            if (json.ValueKind == JsonValueKind.Array)
            {
                rows = json.EnumerateArray().Select(item => item.EnumerateObject().ToDictionary(
                    property => property.Name, property => (object?)property.Value.Clone(), StringComparer.OrdinalIgnoreCase)).ToArray();
                return true;
            }
        }

        if (payload is IReadOnlyDictionary<string, object?> fields && fields.TryGetValue("nodes", out var nodesPayload))
        {
            payload = nodesPayload;
        }

        if (payload is IEnumerable<Dictionary<string, object?>> typedRows)
        {
            rows = typedRows.Select(row => new Dictionary<string, object?>(row, StringComparer.OrdinalIgnoreCase)).ToArray();
            return true;
        }

        rows = [];
        return false;
    }

    private static bool TryExtractPathEntries(object? payload, out IReadOnlyList<PathEntry> entries)
    {
        entries = [];
        if (payload is JsonElement { ValueKind: JsonValueKind.Object } json &&
            json.TryGetProperty("entries", out var jsonEntries) &&
            jsonEntries.ValueKind == JsonValueKind.Array)
        {
            var paths = new List<PathEntry>();
            foreach (var item in jsonEntries.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    !item.TryGetProperty("path", out var pathValue) ||
                    pathValue.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(pathValue.GetString()))
                {
                    return false;
                }

                var size = item.TryGetProperty("sizeBytes", out var sizeValue) &&
                           sizeValue.ValueKind == JsonValueKind.Number &&
                           sizeValue.TryGetInt64(out var bytes) ? bytes : 0L;
                var isDirectory = item.TryGetProperty("isDirectory", out var directory) &&
                                  directory.ValueKind == JsonValueKind.True;
                var icon = item.TryGetProperty("icon", out var iconValue) &&
                           iconValue.ValueKind == JsonValueKind.String ? iconValue.GetString() : null;
                paths.Add(CreatePathEntry(pathValue.GetString()!, size, isDirectory, icon));
            }

            entries = paths;
            return true;
        }

        if (payload is null)
        {
            return false;
        }

        var entriesProperty = payload.GetType().GetProperty("Entries", BindingFlags.Instance | BindingFlags.Public);
        if (entriesProperty?.GetValue(payload) is not System.Collections.IEnumerable rawEntries)
        {
            return false;
        }

        var result = new List<PathEntry>();
        foreach (var raw in rawEntries)
        {
            if (raw is null)
            {
                continue;
            }

            var path = raw.GetType().GetProperty("Path", BindingFlags.Instance | BindingFlags.Public)
                ?.GetValue(raw) as string;
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            var sizeValue = raw.GetType().GetProperty("SizeBytes", BindingFlags.Instance | BindingFlags.Public)
                ?.GetValue(raw);
            var size = sizeValue is null ? 0L : Convert.ToInt64(sizeValue, CultureInfo.InvariantCulture);

            var isDirectory = raw.GetType().GetProperty("IsDirectory", BindingFlags.Instance | BindingFlags.Public)
                ?.GetValue(raw) is true;
            var icon = raw.GetType().GetProperty("Icon", BindingFlags.Instance | BindingFlags.Public)
                ?.GetValue(raw) as string;
            result.Add(CreatePathEntry(path, size, isDirectory, icon));
        }

        entries = result;
        return true;
    }

    private static PathEntry CreatePathEntry(string path, long size, bool isDirectory, string? icon)
    {
        var normalizedPath = path.Trim();
        var isHttps = LegacyImportPathIdentity.TryGetHttpsUri(normalizedPath, out var uri);
        return new PathEntry(normalizedPath, size, isHttps, isHttps ? uri!.Host : null, isDirectory, icon);
    }

    private static IReadOnlyList<CatalogDocument> BuildEntriesFromRows(
        IReadOnlyList<Dictionary<string, object?>> rows, Action? reportPropertyFallback, bool nativeJson, bool wrapStructuredRoots)
    {
        if (nativeJson &&
            rows.Any(row => !string.IsNullOrWhiteSpace(ReadString(row, "fullPath"))))
        {
            try
            {
                return BuildPathBearingEntries(rows, reportPropertyFallback, nativeJson: true);
            }
            catch (DuplicateHistoricalAscdPathException exception)
            {
                throw new DuplicateNativeJsonPathException(exception.EntryPath);
            }
            catch (InvalidHistoricalAscdPathException exception)
            {
                throw new UnrepresentableNativeJsonPathException(exception.EntryPath, UiKeys.NativeJsonInvalidPath);
            }
            catch (InvalidHistoricalAscdParentException exception)
            {
                throw new UnrepresentableNativeJsonPathException(exception.EntryId, UiKeys.NativeJsonInvalidParent);
            }
        }

        if (rows.Any(IsHistoricalAscdRow) ||
            rows.Any(row => row.GetValueOrDefault("properties") is IReadOnlyDictionary<string, JsonElement>) &&
            rows.Any(row => !string.IsNullOrWhiteSpace(ReadString(row, "fullPath"))))
        {
            return BuildPathBearingEntries(rows, reportPropertyFallback, nativeJson: false);
        }

        if (rows.Count > 0 && rows.All(row => !string.IsNullOrWhiteSpace(ReadString(row, "fullPath"))))
        {
            return BuildEntriesFromPaths(rows.Select(row => new PathEntry(
                ReadString(row, "fullPath"), ReadLong(row, "size", "sizeBytes"), false, null,
                ReadString(row, "kind").Equals("folder", StringComparison.OrdinalIgnoreCase),
                ReadString(row, "icon", "Icon"))).ToArray());
        }

        var structured = BuildStructuredEntries(rows, reportPropertyFallback, nativeJson);
        return wrapStructuredRoots ? WrapImportedRoots(structured) : structured;
    }

    private static bool IsHistoricalAscdRow(Dictionary<string, object?> row) =>
        LegacyAscdPropertyValueCodec.IsHistoricalPropertiesMarkup(ReadString(row, "properties"));

    private static IReadOnlyList<CatalogDocument> BuildPathBearingEntries(
        IReadOnlyList<Dictionary<string, object?>> rows, Action? reportPropertyFallback, bool nativeJson)
    {
        var structured = new List<Dictionary<string, object?>>();
        var paths = new List<PathEntry>();
        var anchors = new List<PathEntry>();
        PathEntry ProjectPath(string path, long size, bool directory, string? icon) =>
            nativeJson ? new PathEntry(path, size, false, null, directory, icon) : CreatePathEntry(path, size, directory, icon);

        var allHavePaths = rows.All(row => !string.IsNullOrWhiteSpace(ReadString(row, "fullPath")));
        foreach (var row in rows)
        {
            var path = ReadString(row, "fullPath");
            var sourceId = ReadString(row, "id", "nodeId");
            if (!allHavePaths && !string.IsNullOrEmpty(ReadEntryName(row)))
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    structured.Add(row);
                    continue;
                }

                if (string.IsNullOrEmpty(sourceId))
                {
                    sourceId = $"doc-{Guid.NewGuid():N}";
                    structured.Add(new Dictionary<string, object?>(row, StringComparer.OrdinalIgnoreCase)
                    {
                        ["id"] = sourceId
                    });
                }
                else
                {
                    structured.Add(row);
                }

                anchors.Add(ProjectPath(path, 0L, IsPathDirectory(row), icon: null) with
                {
                    SourceId = sourceId,
                    Properties = new PropertiesCollection()
                });
                continue;
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                throw new InvalidHistoricalAscdPathException(path);
            }

            var size = ReadLong(row, "size", "sizeBytes");
            var icon = ReadString(row, "icon");
            PathEntry entry;
            if (allHavePaths)
            {
                // Keep the existing all-fullPath interpretation, including its synthetic IDs.
                var directory = ReadString(row, "kind").Equals("folder", StringComparison.OrdinalIgnoreCase);
                entry = new PathEntry(path, directory ? 0L : size, false, null, directory, icon);
            }
            else
            {
                entry = ProjectPath(path, size, IsPathDirectory(row), icon);
            }

            var status = ReadString(row, "status", "statusName");
            var properties = ReadRowProperties(row, status, icon, reportPropertyFallback, nativeJson);

            var sourceParentId = ReadString(row, "parentId");
            paths.Add(entry with
            {
                Properties = properties,
                SourceId = allHavePaths ? null : sourceId,
                SourceParentId = allHavePaths || sourceParentId is "" or "-1" ? null : sourceParentId,
                Status = string.IsNullOrEmpty(status) ? null : status,
                ContentsState = ReadContentsState(row, properties)
            });
        }

        var entries = BuildStructuredEntries(structured, reportPropertyFallback, nativeJson).ToDictionary(document => document.Id, StringComparer.Ordinal);
        var retainedIds = entries.Keys.ToHashSet(StringComparer.Ordinal);
        if (paths.Count > 0)
        {
            var matchedAnchorIds = new HashSet<string>(StringComparer.Ordinal);
            var pathTerminalParents = new Dictionary<string, string?>(StringComparer.Ordinal);
            var projectedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var document in BuildEntriesFromPaths(paths, pathTerminalParents, anchors, matchedAnchorIds, nativeJson))
            {
                if (!projectedIds.Add(document.Id))
                {
                    throw new DuplicateCatalogEntryIdException(document.Id);
                }

                if (matchedAnchorIds.Contains(document.Id))
                {
                    // The structured document is authoritative; the path only anchors its children.
                    continue;
                }

                if (document is { Id: "library", ParentId: null } &&
                    entries.TryGetValue(document.Id, out var structuredRoot) &&
                    structuredRoot.ParentId is null && structuredRoot.Type == CatalogDocumentType.Folder)
                {
                    // Both groups share the desktop's reserved root, with the structured row
                    // providing its actual name and metadata.
                    continue;
                }

                if (!entries.TryAdd(document.Id, document))
                {
                    throw new DuplicateCatalogEntryIdException(document.Id);
                }
            }

            if (!allHavePaths)
            {
                ApplyHistoricalAscdPathParents(entries, pathTerminalParents);
            }

            retainedIds.UnionWith(pathTerminalParents.Keys);
        }

        if (allHavePaths || paths.Count == 0)
        {
            return entries.Values.ToArray();
        }

        // Keep only synthetic ancestors needed by actual rows, not scaffolding used solely
        // to resolve a structured anchor.
        foreach (var id in retainedIds.ToArray())
        {
            var currentId = id;
            while (entries.TryGetValue(currentId, out var current) && current.ParentId is { } parent &&
                   entries.ContainsKey(parent) && retainedIds.Add(parent))
            {
                currentId = parent;
            }
        }

        var retainedEntries = entries.Values.Where(document => retainedIds.Contains(document.Id)).ToArray();

        // A named entry may refer to a path terminal's explicit ID. Count archive
        // children after remapping those IDs and joining both groups.
        var childCounts = retainedEntries.Where(document =>
                document.ParentId is { } parent && parent != document.Id && entries.ContainsKey(parent))
            .GroupBy(document => document.ParentId!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.LongCount(), StringComparer.Ordinal);
        return retainedEntries.Select(document =>
        {
            var count = childCounts.GetValueOrDefault(document.Id);
            return document.Type == CatalogDocumentType.File && document.ChildrenCount != count
                ? CopyImportedDocument(document, document.Id, document.ParentId, count)
                : document;
        }).ToArray();
    }

    private static void ApplyHistoricalAscdPathParents(
        Dictionary<string, CatalogDocument> entries, IReadOnlyDictionary<string, string?> pathTerminalParents)
    {
        foreach (var (id, requestedParent) in pathTerminalParents)
        {
            if (requestedParent is not { Length: > 0 } parentId)
            {
                continue;
            }

            var entry = entries[id];
            if (!entries.TryGetValue(parentId, out var parent))
            {
                throw new InvalidHistoricalAscdParentException(id, parentId, InvalidHistoricalAscdParentException.Missing);
            }

            if (parent.Type == CatalogDocumentType.NetworkResource)
            {
                throw new InvalidHistoricalAscdParentException(id, parentId, InvalidHistoricalAscdParentException.NotContainer);
            }

            if (entry.ParentId is { } pathParent && !pathParent.Equals(parentId, StringComparison.Ordinal) &&
                pathTerminalParents.ContainsKey(pathParent))
            {
                throw new InvalidHistoricalAscdParentException(id, parentId, InvalidHistoricalAscdParentException.PathConflict);
            }

            // An explicit parent can replace synthetic scaffolding created by the path.
            entries[id] = CopyImportedDocument(entry, id, parentId, entry.ChildrenCount);
        }

        // A projected path or matched anchor can create an edge even without an explicit
        // parentId on the path record. Validate every participating chain after joining.
        var validated = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in pathTerminalParents.Keys)
        {
            var chain = new HashSet<string>(StringComparer.Ordinal);
            var firstParent = entries[id].ParentId ?? id;
            string? currentId = id;
            while (currentId is not null && !validated.Contains(currentId))
            {
                if (!chain.Add(currentId))
                {
                    throw new InvalidHistoricalAscdParentException(id, firstParent, InvalidHistoricalAscdParentException.Cycle);
                }

                if (!entries.TryGetValue(currentId, out var current))
                {
                    throw new InvalidHistoricalAscdParentException(id, currentId, InvalidHistoricalAscdParentException.Missing);
                }

                if (current.ParentId is { } parentId && entries.TryGetValue(parentId, out var parent) &&
                    parent.Type == CatalogDocumentType.NetworkResource)
                {
                    throw new InvalidHistoricalAscdParentException(id, parentId, InvalidHistoricalAscdParentException.NotContainer);
                }

                currentId = current.ParentId;
            }

            validated.UnionWith(chain);
        }
    }

    private static bool IsPathDirectory(Dictionary<string, object?> row)
    {
        var kind = ReadString(row, "kind", "type");
        return kind.Equals("folder", StringComparison.OrdinalIgnoreCase) ||
            kind.Equals("media", StringComparison.OrdinalIgnoreCase) ||
            kind.Equals("networkfolder", StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<CatalogDocument> BuildStructuredEntries(
        IReadOnlyList<Dictionary<string, object?>> rows, Action? reportPropertyFallback, bool nativeJson)
    {
        var accepted = new List<(Dictionary<string, object?> Row, string Id, string Name, string? ParentId)>(rows.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var id = ReadString(row, "id");
            if (string.IsNullOrWhiteSpace(id)) id = ReadString(row, "nodeId");
            if (!string.IsNullOrWhiteSpace(id) && !ids.Add(id))
            {
                throw new DuplicateCatalogEntryIdException(id);
            }

            var name = ReadEntryName(row);
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            var parentId = ReadString(row, "parentId");
            if (string.IsNullOrWhiteSpace(parentId) || string.Equals(parentId, "-1", StringComparison.Ordinal))
            {
                parentId = null;
            }

            accepted.Add((row, string.IsNullOrWhiteSpace(id) ? $"doc-{Guid.NewGuid():N}" : id, name, parentId));
        }

        // Some formats omit the archive count or retain a count from a larger catalog.
        // Count only direct links between actual imported entries.
        var acceptedIds = accepted.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
        var childCounts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var entry in accepted)
        {
            if (entry.ParentId is { } parentId && entry.Id != parentId && acceptedIds.Contains(parentId))
            {
                childCounts[parentId] = childCounts.GetValueOrDefault(parentId) + 1;
            }
        }

        var results = new List<CatalogDocument>(accepted.Count);
        foreach (var (row, id, name, parentId) in accepted)
        {
            var normalizedType = ReadString(row, "type").ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(normalizedType)) normalizedType = ReadString(row, "kind").ToLowerInvariant();
            var documentType = normalizedType switch
            {
                "folder" => CatalogDocumentType.Folder,
                "file" => CatalogDocumentType.File,
                "media" => CatalogDocumentType.Media,
                // Collection entries (e.g. Tellico items) are catalog objects, not
                // filesystem files; they map to media rather than falling through.
                "entry" => CatalogDocumentType.Media,
                "networkfolder" => CatalogDocumentType.NetworkFolder,
                "networkresource" => CatalogDocumentType.NetworkResource,
                _ => CatalogDocumentType.Media
            };
            var status = ReadString(row, "status");
            if (string.IsNullOrWhiteSpace(status))
            {
                status = ReadString(row, "statusName");
            }

            var icon = ReadString(row, "icon");
            if (string.IsNullOrWhiteSpace(icon))
            {
                icon = ReadString(row, "Icon");
            }

            var properties = ReadRowProperties(row, status, icon, reportPropertyFallback, nativeJson);

            results.Add(new CatalogDocument
            {
                Id = id,
                Name = name,
                ParentId = parentId,
                Type = documentType,
                Size = ReadLong(row, "size", "sizeBytes"),
                ChildrenCount = documentType == CatalogDocumentType.File
                    ? childCounts.GetValueOrDefault(id)
                    : ReadLong(row, "childrenCount"),
                ContentsState = ReadContentsState(row, properties),
                Status = string.IsNullOrWhiteSpace(status) ? null : status,
                Properties = properties
            });
        }

        return results;
    }

    private static PropertiesCollection ReadRowProperties(
        IReadOnlyDictionary<string, object?> row, string status, string icon, Action? reportPropertyFallback, bool nativeJson)
    {
        if (!row.TryGetValue("properties", out var rawProps) || rawProps is null)
        {
            row.TryGetValue("Properties", out rawProps);
        }

        var properties = rawProps is not null
            ? ReadPropertyBag(new PropertiesCollection(), rawProps, reportPropertyFallback, nativeJson)
            : new PropertiesCollection();
        var xml = rawProps is JsonElement { ValueKind: JsonValueKind.String } text ? text.GetString() : rawProps as string;
        if (nativeJson || rawProps is IReadOnlyDictionary<string, JsonElement> ||
            xml is not null && IsAscdPropertyXml(xml))
        {
            if (string.IsNullOrWhiteSpace(status) && string.IsNullOrWhiteSpace(icon))
            {
                return properties;
            }

            // Wrapper metadata supplies defaults. Stage it ordinally so any distinct custom
            // aliases survive and an explicit canonical property keeps its own value.
            var exact = new Dictionary<string, object?>(properties, StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(status))
            {
                exact.TryAdd("StatusName", status);
            }

            if (!string.IsNullOrWhiteSpace(icon))
            {
                exact.TryAdd(KnownPropertyKeys.Icon, icon);
            }

            return new PropertiesCollection(exact);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            properties["StatusName"] = status;
        }

        if (!string.IsNullOrWhiteSpace(icon) && !properties.ContainsKey(KnownPropertyKeys.Icon))
        {
            properties[KnownPropertyKeys.Icon] = icon;
        }

        return properties;
    }

    private static SkyCD.Documents.Collections.PropertiesCollection ReadPropertyBag(
        SkyCD.Documents.Collections.PropertiesCollection target, object rawProps, Action? reportPropertyFallback, bool nativeJson)
    {
        if (rawProps is JsonElement { ValueKind: JsonValueKind.String } text)
        {
            rawProps = text.GetString() ?? string.Empty;
        }

        if (rawProps is IReadOnlyDictionary<string, JsonElement> ascdProperties)
        {
            var exact = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (key, property) in ascdProperties)
            {
                if (NativeJsonPropertyValue.TryRead(property, out var value))
                {
                    exact.Add(key, value);
                }
                else
                {
                    exact.Add(key, property.GetRawText());
                    reportPropertyFallback?.Invoke();
                }
            }

            return new PropertiesCollection(exact);
        }

        if (nativeJson && rawProps is JsonElement { ValueKind: JsonValueKind.Object } jsonProperties)
        {
            var exact = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var prop in jsonProperties.EnumerateObject())
            {
                if (exact.ContainsKey(prop.Name))
                {
                    throw new DuplicateNativeJsonPropertyException(prop.Name);
                }

                if (NativeJsonPropertyValue.TryRead(prop.Value, out var value))
                {
                    exact.Add(prop.Name, value);
                }
                else
                {
                    exact.Add(prop.Name, prop.Value.GetRawText());
                    reportPropertyFallback?.Invoke();
                }
            }

            return new SkyCD.Documents.Collections.PropertiesCollection(exact);
        }

        if (rawProps is JsonElement json && json.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in json.EnumerateObject())
            {
                target[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                    JsonValueKind.Number => prop.Value.GetRawText(),
                    JsonValueKind.True or JsonValueKind.False => prop.Value.GetBoolean(),
                    JsonValueKind.Array when prop.Name.Equals("Tags", StringComparison.OrdinalIgnoreCase) =>
                        prop.Value.EnumerateArray().Select(static value => value.ValueKind == JsonValueKind.String
                            ? value.GetString() ?? string.Empty
                            : value.GetRawText()).ToList(),
                    _ => prop.Value.GetRawText()
                };
            }
        }
        else if (rawProps is IDictionary<string, object?> dict)
        {
            foreach (var (key, value) in dict)
            {
                if (value is not null)
                {
                    target[key] = value;
                }
            }
        }
        else if (rawProps is string xml && IsAscdPropertyXml(xml))
        {
            try
            {
                using var input = new StringReader(xml);
                using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
                var root = XElement.Load(reader);
                if (root.Name == "ArrayOfScdPropertyItem")
                {
                    return new PropertiesCollection(LegacyAscdPropertyValueCodec.ReadOriginalProperties(root));
                }

                if (root.Name != "properties")
                {
                    return target;
                }

                var exact = new Dictionary<string, object?>(StringComparer.Ordinal);
                var historical = (string?)root.Attribute(LegacyAscdPropertyValueCodec.HistoricalJsonObjectAttribute) == "1";
                var saveNames = historical ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
                var storedNames = historical ? new HashSet<string>(StringComparer.CurrentCultureIgnoreCase) : null;
                foreach (var property in root.Elements("property"))
                {
                    if ((string?)property.Attribute("name") is { Length: > 0 } name &&
                        (string?)property.Attribute("value") is { } value)
                    {
                        if (historical && (!saveNames!.Add(name) || !storedNames!.Add(name)))
                        {
                            throw new UnsupportedHistoricalAscdPropertyException(name);
                        }

                        exact[name] = LegacyAscdPropertyValueCodec.ReadProperty(property, value);
                    }
                }

                return new SkyCD.Documents.Collections.PropertiesCollection(exact);
            }
            catch (XmlException)
            {
                // Older catalogs may contain opaque or malformed optional property data.
            }
        }
        return target;
    }

    private static bool IsAscdPropertyXml(string xml) =>
        xml.TrimStart().StartsWith("<properties", StringComparison.Ordinal) ||
        LegacyAscdPropertyValueCodec.IsOriginalPropertiesMarkup(xml);

    private static IReadOnlyList<CatalogDocument> BuildEntriesFromPaths(IReadOnlyList<PathEntry> pathEntries,
        IDictionary<string, string?>? ownedParents = null, IReadOnlyList<PathEntry>? anchors = null,
        ISet<string>? matchedAnchorIds = null, bool nativeJson = false)
    {
        var entries = new Dictionary<string, CatalogDocument>(StringComparer.Ordinal);
        var rootId = "library";
        entries[rootId] = new CatalogDocument
        {
            Id = rootId,
            Name = "Library",
            ParentId = null,
            Type = CatalogDocumentType.Folder,
            Size = 0,
            ChildrenCount = 0
        };

        var ownedTerminals = new Dictionary<string, (string? SourceId, string? SourceParentId, bool HasMetadata)>(StringComparer.Ordinal);
        foreach (var pathEntry in pathEntries
                     .OrderBy(static entry => entry.IsHttps ? 0 : 1)
                     .ThenBy(static entry => entry.Domain, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static entry => entry.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (pathEntry.IsHttps)
            {
                BuildHttpsEntry(entries, rootId, pathEntry, ownedTerminals);
                continue;
            }

            var parts = LegacyImportPathIdentity.SplitFileSystemPath(pathEntry.Path);
            if (parts.Length == 0)
            {
                if (pathEntry.Properties is not null)
                {
                    throw new InvalidHistoricalAscdPathException(pathEntry.Path);
                }

                continue;
            }

            var currentParentId = rootId;
            for (var i = 0; i < parts.Length; i++)
            {
                var name = parts[i];
                var isFile = i == parts.Length - 1 && !pathEntry.IsDirectory;
                var isMediaRoot = i == 0 &&
                                  ((name.Length == 2 && char.IsLetter(name[0]) && name[1] == ':') ||
                                   (name.StartsWith('[') && name.EndsWith(']')));
                var id = CreateImportedNodeId(currentParentId, name);
                var isOwnedTerminal = pathEntry.Properties is not null && i == parts.Length - 1;
                if (isOwnedTerminal)
                {
                    if (entries.TryGetValue(id, out var existing) && existing.Type == CatalogDocumentType.NetworkFolder)
                    {
                        if (HasHistoricalPathMetadata(pathEntry))
                        {
                            throw new DuplicateHistoricalAscdPathException(pathEntry.Path);
                        }

                        isOwnedTerminal = false;
                    }
                    else
                    {
                        isOwnedTerminal = RegisterHistoricalPathTerminal(ownedTerminals, id, pathEntry);
                    }
                }

                if (nativeJson && entries.TryGetValue(id, out var existingNode) &&
                    ((i < parts.Length - 1 && existingNode.Type == CatalogDocumentType.File) ||
                     (isOwnedTerminal && isFile && existingNode.Type != CatalogDocumentType.File)))
                {
                    throw new UnrepresentableNativeJsonPathException(pathEntry.Path, UiKeys.NativeJsonFilePathConflict);
                }

                if (!isOwnedTerminal && entries.ContainsKey(id))
                {
                    currentParentId = id;
                    continue;
                }

                var entryProperties = isOwnedTerminal ? pathEntry.Properties! : new PropertiesCollection();
                if ((isFile || isOwnedTerminal) && !string.IsNullOrWhiteSpace(pathEntry.Icon) && !entryProperties.ContainsKey(KnownPropertyKeys.Icon))
                {
                    entryProperties[KnownPropertyKeys.Icon] = pathEntry.Icon;
                }

                entries[id] = new CatalogDocument
                {
                    Id = id,
                    Name = name,
                    ParentId = currentParentId,
                    Type = isFile
                        ? CatalogDocumentType.File
                        : isMediaRoot
                            ? CatalogDocumentType.Media
                            : CatalogDocumentType.Folder,
                    Size = isFile || isOwnedTerminal ? pathEntry.Size : 0L,
                    ChildrenCount = 0L,
                    Status = isOwnedTerminal ? pathEntry.Status : null,
                    ContentsState = isOwnedTerminal ? pathEntry.ContentsState : CatalogContentsState.Known,
                    Properties = entryProperties
                };

                currentParentId = id;
            }
        }

        if (anchors is not null && matchedAnchorIds is not null)
        {
            foreach (var anchor in anchors)
            {
                if (GetPathAnchorId(rootId, anchor) is not { } id || !entries.ContainsKey(id))
                {
                    continue;
                }

                if (!ownedTerminals.TryAdd(id, (anchor.SourceId, SourceParentId: null, HasMetadata: true)))
                {
                    throw new DuplicateHistoricalAscdPathException(anchor.Path);
                }

                matchedAnchorIds.Add(anchor.SourceId!);
            }
        }

        if (ownedParents is not null)
        {
            foreach (var (pathId, terminal) in ownedTerminals)
            {
                var id = RemapPathEntryId(pathId, ownedTerminals);
                if (!ownedParents.TryAdd(id, terminal.SourceParentId))
                {
                    throw new DuplicateCatalogEntryIdException(id);
                }
            }
        }

        return ownedTerminals.Count == 0 ? entries.Values.ToArray() : entries.Values.Select(document =>
        {
            var id = RemapPathEntryId(document.Id, ownedTerminals);
            var parentId = document.ParentId is { } parent ? RemapPathEntryId(parent, ownedTerminals) : null;
            return id == document.Id && parentId == document.ParentId
                ? document : CopyImportedDocument(document, id, parentId, document.ChildrenCount);
        }).ToArray();
    }

    private static string? GetPathAnchorId(string rootId, PathEntry anchor)
    {
        if (anchor.IsHttps && anchor.Domain is { } domain)
        {
            return CreateHttpsResourceId(CreateImportedNodeId(rootId, domain), anchor.Path);
        }

        var parts = LegacyImportPathIdentity.SplitFileSystemPath(anchor.Path);
        if (parts.Length == 0)
        {
            return null;
        }

        var id = rootId;
        foreach (var part in parts)
        {
            id = CreateImportedNodeId(id, part);
        }

        return id;
    }

    private static string CreateHttpsResourceId(string domainNodeId, string path) =>
        CreateImportedNodeId(domainNodeId, new Uri(path).AbsoluteUri, ignoreCase: false);

    private static CatalogDocument CopyImportedDocument(CatalogDocument document, string id, string? parentId,
        long childrenCount) => new()
        {
            Id = id,
            Name = document.Name,
            ParentId = parentId,
            Type = document.Type,
            Size = document.Size,
            ChildrenCount = childrenCount,
            ContentsState = document.ContentsState,
            Status = document.Status,
            UnresolvedAscdStatus = document.UnresolvedAscdStatus,
            Properties = document.Properties
        };

    private static bool HasHistoricalPathMetadata(PathEntry entry) =>
        entry.Properties is { Count: > 0 } || !string.IsNullOrWhiteSpace(entry.SourceId) || entry.SourceParentId is not null ||
        !string.IsNullOrWhiteSpace(entry.Icon) || entry.ContentsState != CatalogContentsState.Known;

    private static bool RegisterHistoricalPathTerminal(
        Dictionary<string, (string? SourceId, string? SourceParentId, bool HasMetadata)> terminals, string id, PathEntry entry)
    {
        var hasMetadata = HasHistoricalPathMetadata(entry);
        if (terminals.TryAdd(id, (entry.SourceId, entry.SourceParentId, hasMetadata)))
        {
            return true;
        }

        if (hasMetadata || terminals[id].HasMetadata)
        {
            throw new DuplicateHistoricalAscdPathException(entry.Path);
        }

        // Ordinary path aliases keep their existing first-record-wins behavior.
        return false;
    }

    private static string RemapPathEntryId(string id,
        IReadOnlyDictionary<string, (string? SourceId, string? SourceParentId, bool HasMetadata)> ownedTerminals) =>
        ownedTerminals.TryGetValue(id, out var terminal) && terminal.SourceId is { Length: > 0 } sourceId ? sourceId : id;

    private static void BuildHttpsEntry(IDictionary<string, CatalogDocument> entries, string rootId, PathEntry pathEntry,
        Dictionary<string, (string? SourceId, string? SourceParentId, bool HasMetadata)> ownedTerminals)
    {
        if (string.IsNullOrWhiteSpace(pathEntry.Domain))
        {
            return;
        }

        var domainNodeId = CreateImportedNodeId(rootId, pathEntry.Domain);
        if (!entries.ContainsKey(domainNodeId))
        {
            entries[domainNodeId] = new CatalogDocument
            {
                Id = domainNodeId,
                Name = pathEntry.Domain,
                ParentId = rootId,
                Type = CatalogDocumentType.NetworkFolder,
                Size = 0L,
                ChildrenCount = 0L
            };
        }

        var resourceNodeId = CreateHttpsResourceId(domainNodeId, pathEntry.Path);
        if (pathEntry.Properties is not null && !RegisterHistoricalPathTerminal(ownedTerminals, resourceNodeId, pathEntry))
        {
            return;
        }

        if (!entries.ContainsKey(resourceNodeId))
        {
            var entryProperties = pathEntry.Properties ?? new PropertiesCollection();
            if (!string.IsNullOrWhiteSpace(pathEntry.Icon) && !entryProperties.ContainsKey(KnownPropertyKeys.Icon))
            {
                entryProperties[KnownPropertyKeys.Icon] = pathEntry.Icon;
            }

            entries[resourceNodeId] = new CatalogDocument
            {
                Id = resourceNodeId,
                Name = pathEntry.Path,
                ParentId = domainNodeId,
                Type = CatalogDocumentType.NetworkResource,
                Size = pathEntry.Size,
                ChildrenCount = 0L,
                Status = pathEntry.Status,
                ContentsState = pathEntry.ContentsState,
                Properties = entryProperties
            };
        }
    }

    private static CatalogContentsState ReadContentsState(
        IReadOnlyDictionary<string, object?> row,
        SkyCD.Documents.Collections.PropertiesCollection properties)
    {
        var raw = ReadString(row, "contentsState", "ContentsState");
        if (string.IsNullOrWhiteSpace(raw) &&
            properties.TryGetValue("ContentsState", out var propertyValue))
        {
            raw = propertyValue switch
            {
                JsonElement json when json.ValueKind == JsonValueKind.String => json.GetString() ?? string.Empty,
                JsonElement json => json.ToString(),
                _ => propertyValue?.ToString() ?? string.Empty
            };
        }

        return Enum.TryParse<CatalogContentsState>(raw, ignoreCase: true, out var parsed)
            ? parsed
            : CatalogContentsState.Known;
    }

    private static string? ReadEntryName(IReadOnlyDictionary<string, object?> row) =>
        row.TryGetValue("name", out var value) && value is not JsonElement { ValueKind: JsonValueKind.Null }
            ? value?.ToString()
            : null;

    private static string ReadString(IReadOnlyDictionary<string, object?> row, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (row.TryGetValue(key, out var value) && value is not null)
            {
                var str = value is JsonElement { ValueKind: JsonValueKind.Null } ? string.Empty : value.ToString() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(str))
                {
                    return str;
                }
            }
        }

        return string.Empty;
    }

    private static long ReadLong(IReadOnlyDictionary<string, object?> row, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (!row.TryGetValue(key, out var value) || value is null)
            {
                continue;
            }

            if (value is long direct)
            {
                return direct;
            }

            if (long.TryParse(value.ToString(), out var parsed))
            {
                return parsed;
            }
        }

        return 0L;
    }

    private static string CreateImportedNodeId(string parentId, string name, bool ignoreCase = true)
    {
        // Catalog paths and URLs can exceed Couchbase's document-ID limit.
        // Hash each parent/name pair so IDs stay bounded at every tree depth.
        var identity = parentId + "/" + (ignoreCase ? LegacyImportPathIdentity.Fold(name) : name);
        return "import-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    private sealed record PathEntry(string Path, long Size, bool IsHttps, string? Domain, bool IsDirectory, string? Icon = null,
        PropertiesCollection? Properties = null, string? SourceId = null, string? Status = null,
        CatalogContentsState ContentsState = CatalogContentsState.Known, string? SourceParentId = null);
}

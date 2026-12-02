using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Catalog;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private static IReadOnlyList<CatalogDocument> ExtractCatalogEntries(object? payload) =>
        ExtractCatalogEntriesCore(payload, nativeJsonPropertyFallback: null);

    internal static IReadOnlyList<CatalogDocument> ExtractCatalogEntriesForFormat(
        object? payload, string formatId, Action reportPropertyFallback) =>
        formatId.Equals("skycd-json", StringComparison.OrdinalIgnoreCase)
            ? ExtractCatalogEntriesCore(payload, reportPropertyFallback)
            : ExtractCatalogEntries(payload);

    private static IReadOnlyList<CatalogDocument> ExtractCatalogEntriesCore(
        object? payload, Action? nativeJsonPropertyFallback)
    {
        if (TryExtractRows(payload, out var rows))
        {
            return BuildEntriesFromRows(rows, nativeJsonPropertyFallback);
        }

        if (TryExtractPathEntries(payload, out var pathEntries))
        {
            return BuildEntriesFromPaths(pathEntries);
        }

        throw new InvalidCatalogPayloadException();
    }

    private static IReadOnlyList<TagDocument> ExtractTagDefinitions(object? payload)
    {
        if (payload is not JsonElement { ValueKind: JsonValueKind.Object } json ||
            !json.TryGetProperty("tagDefinitions", out var definitions))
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
        var isHttps = Uri.TryCreate(normalizedPath, UriKind.Absolute, out var uri) &&
                      uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        return new PathEntry(normalizedPath, size, isHttps, isHttps ? uri!.Host : null, isDirectory, icon);
    }

    private static IReadOnlyList<CatalogDocument> BuildEntriesFromRows(
        IReadOnlyList<Dictionary<string, object?>> rows, Action? nativeJsonPropertyFallback)
    {
        if (rows.Count > 0 && rows.All(row => !string.IsNullOrWhiteSpace(ReadString(row, "fullPath"))))
        {
            return BuildEntriesFromPaths(rows.Select(row => new PathEntry(
                ReadString(row, "fullPath"), ReadLong(row, "size", "sizeBytes"), false, null,
                ReadString(row, "kind").Equals("folder", StringComparison.OrdinalIgnoreCase),
                ReadString(row, "icon", "Icon"))).ToArray());
        }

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

            var name = ReadString(row, "name");
            if (string.IsNullOrWhiteSpace(name))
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

            var properties = new SkyCD.Documents.Collections.PropertiesCollection();
            if (row.TryGetValue("properties", out var rawProps) && rawProps is not null)
            {
                CopyProperties(properties, rawProps, nativeJsonPropertyFallback);
            }
            else if (row.TryGetValue("Properties", out rawProps) && rawProps is not null)
            {
                CopyProperties(properties, rawProps, nativeJsonPropertyFallback);
            }

            if (!string.IsNullOrWhiteSpace(status))
            {
                properties["StatusName"] = status;
            }

            if (!string.IsNullOrWhiteSpace(icon) && !properties.ContainsKey("Icon"))
            {
                properties["Icon"] = icon;
            }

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

    private static void CopyProperties(
        SkyCD.Documents.Collections.PropertiesCollection target, object rawProps, Action? nativeJsonPropertyFallback)
    {
        if (rawProps is JsonElement { ValueKind: JsonValueKind.String } text)
        {
            rawProps = text.GetString() ?? string.Empty;
        }

        if (rawProps is JsonElement { ValueKind: JsonValueKind.Object } nativeJson &&
            nativeJsonPropertyFallback is not null)
        {
            // The PropertiesCollection uses the current culture. Save snapshots also compare names
            // with OrdinalIgnoreCase, so reject collisions in either representation.
            var savePropertyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in nativeJson.EnumerateObject())
            {
                if (target.ContainsKey(prop.Name) || !savePropertyNames.Add(prop.Name))
                {
                    throw new DuplicateNativeJsonPropertyException(prop.Name);
                }

                if (NativeJsonPropertyValue.TryRead(prop.Value, out var value))
                {
                    target[prop.Name] = value;
                }
                else
                {
                    target[prop.Name] = prop.Value.GetRawText();
                    nativeJsonPropertyFallback();
                }
            }

            return;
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
        else if (rawProps is string xml && xml.TrimStart().StartsWith("<properties", StringComparison.Ordinal))
        {
            try
            {
                using var input = new StringReader(xml);
                using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
                var root = XElement.Load(reader);
                if (root.Name != "properties")
                {
                    return;
                }

                foreach (var property in root.Elements("property"))
                {
                    if ((string?)property.Attribute("name") is { Length: > 0 } name &&
                        (string?)property.Attribute("value") is { } value)
                    {
                        target[name] = value;
                    }
                }
            }
            catch (XmlException)
            {
                // Older catalogs may contain opaque or malformed optional property data.
            }
        }
    }

    private static IReadOnlyList<CatalogDocument> BuildEntriesFromPaths(IReadOnlyList<PathEntry> pathEntries)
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

        foreach (var pathEntry in pathEntries
                     .OrderBy(static entry => entry.IsHttps ? 0 : 1)
                     .ThenBy(static entry => entry.Domain, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static entry => entry.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (pathEntry.IsHttps)
            {
                BuildHttpsEntry(entries, rootId, pathEntry);
                continue;
            }

            var parts = pathEntry.Path.Replace('\\', '/')
                .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0)
            {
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
                if (entries.ContainsKey(id))
                {
                    currentParentId = id;
                    continue;
                }

                var entryProperties = new SkyCD.Documents.Collections.PropertiesCollection();
                if (isFile && !string.IsNullOrWhiteSpace(pathEntry.Icon))
                {
                    entryProperties["Icon"] = pathEntry.Icon;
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
                    Size = isFile ? pathEntry.Size : 0L,
                    ChildrenCount = 0L,
                    Properties = entryProperties
                };

                currentParentId = id;
            }
        }

        return entries.Values.ToArray();
    }

    private static void BuildHttpsEntry(IDictionary<string, CatalogDocument> entries, string rootId, PathEntry pathEntry)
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

        var canonicalUrl = new Uri(pathEntry.Path).AbsoluteUri;
        var resourceNodeId = CreateImportedNodeId(domainNodeId, canonicalUrl, ignoreCase: false);
        if (!entries.ContainsKey(resourceNodeId))
        {
            var entryProperties = new SkyCD.Documents.Collections.PropertiesCollection();
            if (!string.IsNullOrWhiteSpace(pathEntry.Icon))
            {
                entryProperties["Icon"] = pathEntry.Icon;
            }

            entries[resourceNodeId] = new CatalogDocument
            {
                Id = resourceNodeId,
                Name = pathEntry.Path,
                ParentId = domainNodeId,
                Type = CatalogDocumentType.NetworkResource,
                Size = pathEntry.Size,
                ChildrenCount = 0L,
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
        var identity = parentId + "/" + (ignoreCase ? name.ToLowerInvariant() : name);
        return "import-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    private sealed record PathEntry(string Path, long Size, bool IsHttps, string? Domain, bool IsDirectory, string? Icon = null);
}

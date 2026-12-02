using System.Collections.Generic;
using System.Linq;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Models;

namespace SkyCD.Plugin.FileFormat.LegacySkyCD.Parsing;

/// <summary>
/// Builds legacy path entries from flat catalog rows, reconstructing the parent chain into
/// backslash-separated paths so path-only legacy formats keep their hierarchy.
/// </summary>
internal static class LegacyRowPaths
{
    public static List<LegacyRowEntry> Build(
        IEnumerable<Dictionary<string, object?>> rows, bool omitCatalogLibraryRoot = false)
    {
        var list = rows.ToList();
        var byId = new Dictionary<string, Dictionary<string, object?>>(System.StringComparer.Ordinal);
        foreach (var row in list)
        {
            var id = ReadString(row, "id");
            if (string.IsNullOrWhiteSpace(id))
            {
                id = ReadString(row, "nodeId");
            }

            if (!string.IsNullOrWhiteSpace(id))
            {
                byId.TryAdd(id, row);
            }
        }

        var paths = new Dictionary<Dictionary<string, object?>, string>();
        Dictionary<string, object?>? wrapper = null;
        if (omitCatalogLibraryRoot && byId.TryGetValue("library", out var library) &&
            ReadString(library, "parentId").Length == 0 &&
            ReadString(library, "name") == "Library" &&
            ReadString(library, "kind").Equals("folder", System.StringComparison.OrdinalIgnoreCase))
        {
            // The desktop importer recreates this root when opening any path-based catalog.
            wrapper = library;
            paths[wrapper] = string.Empty;
        }

        string Resolve(Dictionary<string, object?> row)
        {
            var pending = new Stack<Dictionary<string, object?>>();
            var visited = new HashSet<Dictionary<string, object?>>();
            var current = row;
            while (!paths.ContainsKey(current))
            {
                if (!visited.Add(current))
                {
                    throw new System.IO.InvalidDataException("The legacy catalog cannot represent a cycle in the parent hierarchy.");
                }

                var parentId = ReadString(current, "parentId");
                if (!string.IsNullOrWhiteSpace(parentId) && byId.TryGetValue(parentId, out var parent))
                {
                    pending.Push(current);
                    current = parent;
                    continue;
                }

                var savedPath = ReadString(current, "path").TrimStart('/');
                paths[current] = !string.IsNullOrWhiteSpace(parentId) && !string.IsNullOrWhiteSpace(savedPath)
                    ? savedPath.Replace('/', '\\')
                    : ReadString(current, "name").TrimEnd();
                break;
            }

            var resolved = paths[current];
            while (pending.TryPop(out var child))
            {
                var name = ReadString(child, "name").TrimEnd();
                resolved = resolved.Length == 0 || resolved.EndsWith('\\') ? resolved + name : $"{resolved}\\{name}";
                paths[child] = resolved;
            }

            return resolved;
        }

        var result = new List<LegacyRowEntry>(list.Count);
        foreach (var row in list)
        {
            if (ReferenceEquals(row, wrapper))
            {
                continue;
            }

            var kind = ReadString(row, "kind");
            if (string.IsNullOrWhiteSpace(kind))
            {
                kind = ReadString(row, "type");
            }

            var isFolder = kind.Equals("folder", System.StringComparison.OrdinalIgnoreCase)
                || kind.Equals("media", System.StringComparison.OrdinalIgnoreCase);
            var path = Resolve(row);
            if (isFolder && !path.EndsWith('\\'))
            {
                path += "\\";
            }

            long? size = isFolder ? null : ReadSize(row);
            result.Add(new LegacyRowEntry(path, size, isFolder));
        }

        return result;
    }

    private static long? ReadSize(Dictionary<string, object?> row)
    {
        foreach (var key in new[] { "size", "sizeBytes" })
        {
            if (!TryGet(row, key, out var value) || value is null)
            {
                continue;
            }

            if (long.TryParse(value.ToString(), out var parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    private static string ReadString(Dictionary<string, object?> row, string key) =>
        TryGet(row, key, out var value) ? value?.ToString() ?? string.Empty : string.Empty;

    private static bool TryGet(Dictionary<string, object?> row, string key, out object? value)
    {
        if (row.TryGetValue(key, out value))
        {
            return true;
        }

        foreach (var (candidate, candidateValue) in row)
        {
            if (candidate.Equals(key, System.StringComparison.OrdinalIgnoreCase))
            {
                value = candidateValue;
                return true;
            }
        }

        value = null;
        return false;
    }
}

internal readonly record struct LegacyRowEntry(string Path, long? SizeBytes, bool IsDirectory);

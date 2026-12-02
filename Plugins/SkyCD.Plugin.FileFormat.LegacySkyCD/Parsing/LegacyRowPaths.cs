using System.Collections.Generic;
using System.Linq;

namespace SkyCD.Plugin.FileFormat.LegacySkyCD.Parsing;

/// <summary>
/// Builds legacy path entries from flat catalog rows, reconstructing the parent chain into
/// backslash-separated paths so path-only legacy formats keep their hierarchy.
/// </summary>
internal static class LegacyRowPaths
{
    public static List<LegacyRowEntry> Build(
        IEnumerable<Dictionary<string, object?>> rows, bool omitCatalogLibraryRoot = false, bool textFormat = false)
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
            IsCatalogLibraryRoot("library", ReadString(library, "parentId"), ReadString(library, "name"),
                ReadString(library, "kind")))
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
                var name = ReadString(current, "name").TrimEnd();
                // A standalone part can carry an absolute HTTPS path when an ancestor is absent.
                // Keep its scheme and URL separators intact for the desktop importer.
                paths[current] = string.IsNullOrWhiteSpace(parentId) || string.IsNullOrWhiteSpace(savedPath)
                    ? name
                    : textFormat && IsHttpsPath(savedPath) ? savedPath : savedPath.Replace('/', '\\');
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
        for (var index = 0; index < list.Count; index++)
        {
            var row = list[index];
            if (ReferenceEquals(row, wrapper))
            {
                continue;
            }

            var kind = ReadKind(row);

            var isFolder = IsDirectoryKind(kind);
            var path = Resolve(row);
            var networkUrl = kind.Equals("NetworkFolder", System.StringComparison.OrdinalIgnoreCase) && IsHttpsPath(path);
            var writeAsResource = textFormat && networkUrl;
            if (isFolder && !networkUrl && !path.EndsWith('\\'))
            {
                path += "\\";
            }

            // The desktop imports absolute HTTPS paths as sibling resources beneath their host.
            // Text records can keep their size, but do not encode the URL folder hierarchy.
            long? size = isFolder && !writeAsResource ? null : ReadSize(row);
            result.Add(new LegacyRowEntry(path, size, isFolder && !writeAsResource) { SourceIndex = index });
        }

        return result;
    }

    private static bool IsHttpsPath(string path) =>
        System.Uri.TryCreate(path.Trim(), System.UriKind.Absolute, out var uri) && uri.Scheme == System.Uri.UriSchemeHttps;

    internal static bool IsCatalogLibraryRoot(string id, string? parentId, string name, string kind) =>
        id == "library" && string.IsNullOrEmpty(parentId) && name == "Library" &&
        kind.Equals("folder", System.StringComparison.OrdinalIgnoreCase);

    internal static bool IsDirectoryKind(string kind) =>
        kind.Equals("Folder", System.StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Media", System.StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("NetworkFolder", System.StringComparison.OrdinalIgnoreCase);

    internal static bool IsNetworkKind(string kind) =>
        kind.Equals("NetworkFolder", System.StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("NetworkResource", System.StringComparison.OrdinalIgnoreCase);

    private static string ReadKind(Dictionary<string, object?> row)
    {
        var kind = ReadString(row, "kind");
        return string.IsNullOrWhiteSpace(kind) ? ReadString(row, "type") : kind;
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

internal readonly record struct LegacyRowEntry(string Path, long? SizeBytes, bool IsDirectory)
{
    internal int SourceIndex { get; init; }
}

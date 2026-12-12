using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Parsing;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.FileFormats;

internal sealed class LegacyPathCaseCollisions
{
    private int blankAncestorAffected;
    private string? blankAncestorSample;
    private int affected;
    private string? sample;
    private int normalizedAffected;
    private string? normalizedSample;
    private int fileFolderAffected;
    private string? fileFolderSample;

    internal static bool SupportsFormat(string formatId) =>
        formatId.ToLowerInvariant() is "legacy-scd" or "legacy-cscd" or "legacy-scd-binary";

    public void AddPart(IEnumerable<Dictionary<string, object?>> rows, string formatId,
        CancellationToken cancellationToken)
    {
        List<LegacyRowEntry> projected;
        List<LegacyDecodedPath> paths;
        try
        {
            projected = LegacyRowPaths.Build(rows,
                omitCatalogLibraryRoot: formatId.Equals("legacy-cscd", StringComparison.OrdinalIgnoreCase),
                textFormat: !formatId.Equals("legacy-scd-binary", StringComparison.OrdinalIgnoreCase));
            paths = LegacyDecodedPaths.Read(projected, formatId, cancellationToken).ToList();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            // Leave an invalid hierarchy to the writer's existing error path.
            return;
        }

        foreach (var row in projected.Where(row => row.HasBlankAncestor))
        {
            cancellationToken.ThrowIfCancellationRequested();
            blankAncestorAffected++;
            blankAncestorSample ??= row.Path.TrimEnd('\\');
        }

        var byComponent = new Dictionary<(PathNode? Parent, string FoldedName), PathNode>();
        var nodes = new List<PathNode>();
        var leaves = new List<(PathNode Node, int SourceIndex, string? FilePath)>(paths.Count);
        var exactTerminals = new Dictionary<(PathNode Node, string Spelling), HashSet<int>>();
        foreach (var row in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PathNode? parent = null;
            var components = GetIdentityParts(row.Path.Trim(),
                preserveFileSystemCase: !formatId.Equals("legacy-scd-binary", StringComparison.OrdinalIgnoreCase)).ToArray();
            foreach (var (spelling, identity) in components)
            {
                if (parent is not null)
                {
                    parent.HasChildren = true;
                }

                var key = (parent, identity);
                if (!byComponent.TryGetValue(key, out var node))
                {
                    node = new PathNode(parent, spelling);
                    byComponent.Add(key, node);
                    nodes.Add(node);
                }
                else if (!string.Equals(node.Spelling, spelling, StringComparison.Ordinal))
                {
                    node.IsAliased = true;
                    sample ??= $"{node.Spelling} / {spelling}";
                }

                parent = node;
            }

            if (parent is not null && row.SourceIndex is { } sourceIndex)
            {
                var source = projected[sourceIndex];
                var filePath = !source.IsDirectory && (!row.IsDirectory || source.SizeBytes is >= 0) &&
                    !LegacyImportPathIdentity.TryGetHttpsUri(row.Path.Trim(), out _)
                    ? source.Path : null;
                leaves.Add((parent, sourceIndex, filePath));
                // Filesystem components contain no slash. HTTPS always has one canonical
                // resource component below its canonical host.
                var exactPath = string.Join('/', components.Select(component => component.Spelling));
                var terminal = (parent, exactPath);
                if (!exactTerminals.TryGetValue(terminal, out var sources))
                {
                    sources = [];
                    exactTerminals.Add(terminal, sources);
                }

                sources.Add(sourceIndex);
            }
        }

        // Parents appear before children. This also marks entries whose own names differ but
        // whose reconstructed ancestors collapse together.
        foreach (var node in nodes)
        {
            node.IsAliased |= node.Parent?.IsAliased == true;
        }

        var normalizedSources = new HashSet<int>();
        foreach (var (terminal, sources) in exactTerminals)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (sources.Count > 1)
            {
                normalizedSources.UnionWith(sources);
                normalizedSample ??= terminal.Spelling;
            }
        }

        var fileFolderSources = new HashSet<int>();
        foreach (var leaf in leaves)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (leaf.Node.HasChildren && leaf.FilePath is { } filePath &&
                fileFolderSources.Add(leaf.SourceIndex))
            {
                fileFolderSample ??= filePath;
            }
        }

        fileFolderAffected += fileFolderSources.Count;
        normalizedAffected += normalizedSources.Count;
        affected += leaves.Where(leaf => leaf.Node.IsAliased && !normalizedSources.Contains(leaf.SourceIndex))
            .Select(leaf => leaf.SourceIndex).Distinct().Count();
    }

    public IReadOnlyList<FileFormatDataLossItem> CreateLossItems()
    {
        var items = new List<FileFormatDataLossItem>();
        if (affected > 0)
        {
            items.Add(new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
                LegacyCaseLossNames.PathCaseCollision, affected, sample));
        }

        if (normalizedAffected > 0)
        {
            items.Add(new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
                LegacyCaseLossNames.NormalizedPathCollision, normalizedAffected, normalizedSample));
        }

        if (fileFolderAffected > 0)
        {
            items.Add(new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
                LegacyCaseLossNames.FileFolderConflict, fileFolderAffected, fileFolderSample));
        }

        if (blankAncestorAffected > 0)
        {
            items.Add(new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
                LegacyCaseLossNames.BlankAncestor, blankAncestorAffected, blankAncestorSample));
        }

        return items;
    }

    private static IEnumerable<(string Spelling, string Identity)> GetIdentityParts(string path, bool preserveFileSystemCase)
    {
        if (LegacyImportPathIdentity.TryGetHttpsUri(path, out var uri))
        {
            yield return (uri.Host, LegacyImportPathIdentity.Fold(uri.Host));
            // The desktop uses a case-sensitive resource key below the canonical hostname.
            yield return (uri.AbsoluteUri, uri.AbsoluteUri);
            yield break;
        }

        foreach (var segment in LegacyImportPathIdentity.SplitFileSystemPath(path))
        {
            yield return (segment, preserveFileSystemCase ? segment : LegacyImportPathIdentity.Fold(segment));
        }
    }

    private sealed class PathNode(PathNode? parent, string spelling)
    {
        public PathNode? Parent { get; } = parent;
        public string Spelling { get; } = spelling;
        public bool IsAliased { get; set; }
        public bool HasChildren { get; set; }
    }
}

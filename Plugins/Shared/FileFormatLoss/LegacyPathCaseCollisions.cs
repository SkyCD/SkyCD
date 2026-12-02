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
    private int affected;
    private string? sample;

    internal static bool SupportsFormat(string formatId) =>
        formatId.ToLowerInvariant() is "legacy-scd" or "legacy-cscd" or "legacy-scd-binary";

    public void AddPart(IEnumerable<Dictionary<string, object?>> rows, string formatId,
        CancellationToken cancellationToken)
    {
        List<LegacyDecodedPath> paths;
        try
        {
            var projected = LegacyRowPaths.Build(rows,
                omitCatalogLibraryRoot: formatId.Equals("legacy-cscd", StringComparison.OrdinalIgnoreCase));
            paths = LegacyDecodedPaths.Read(projected, formatId, cancellationToken).ToList();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            // Leave an invalid hierarchy to the writer's existing error path.
            return;
        }

        var byComponent = new Dictionary<(PathNode? Parent, string FoldedName), PathNode>();
        var nodes = new List<PathNode>();
        var leaves = new List<(PathNode Node, int SourceIndex)>(paths.Count);
        foreach (var row in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PathNode? parent = null;
            foreach (var (spelling, identity) in GetIdentityParts(row.Path.Trim()))
            {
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
                leaves.Add((parent, sourceIndex));
            }
        }

        // Parents appear before children. This also marks entries whose own names differ but
        // whose reconstructed ancestors collapse together.
        foreach (var node in nodes)
        {
            node.IsAliased |= node.Parent?.IsAliased == true;
        }

        affected += leaves.Where(leaf => leaf.Node.IsAliased).Select(leaf => leaf.SourceIndex).Distinct().Count();
    }

    public FileFormatDataLossItem? CreateLossItem() =>
        affected == 0 ? null : new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
            LegacyCaseLossNames.PathCaseCollision, affected, sample);

    private static IEnumerable<(string Spelling, string Identity)> GetIdentityParts(string path)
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
            yield return (segment, LegacyImportPathIdentity.Fold(segment));
        }
    }

    private sealed class PathNode(PathNode? parent, string spelling)
    {
        public PathNode? Parent { get; } = parent;
        public string Spelling { get; } = spelling;
        public bool IsAliased { get; set; }
    }
}

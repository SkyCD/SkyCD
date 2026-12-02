using System;
using System.Collections.Generic;
using System.Threading;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Exceptions;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Models;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Parsing;

namespace SkyCD.FileFormats;

internal sealed record LegacyScdBinaryNode(string Parent, string Key, string Text);

internal static class LegacyScdBinaryPaths
{
    internal static List<LegacyScdBinaryNode> BuildNodes(
        IEnumerable<(string Path, long? SizeBytes)> entries, CancellationToken cancellationToken,
        Action<string>? recordOwner = null)
    {
        var nodes = new List<LegacyScdBinaryNode>();
        var keysByPath = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Path.Contains('\0'))
            {
                throw new LegacyNullPathException();
            }

            var segments = entry.Path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            var parentPath = string.Empty;
            var parentKey = string.Empty;
            for (var index = 0; index < segments.Length; index++)
            {
                var path = parentPath.Length == 0 ? segments[index] : parentPath + "\\" + segments[index];
                if (!keysByPath.TryGetValue(path, out var key))
                {
                    key = $"n{nodes.Count + 1:X7}";
                    keysByPath.Add(path, key);
                    var isLeaf = index == segments.Length - 1;
                    var text = isLeaf && entry.SizeBytes is >= 0
                        ? $"[{LegacyScdSize.Format(entry.SizeBytes.Value)}] {segments[index]}"
                        : segments[index];
                    nodes.Add(new LegacyScdBinaryNode(parentKey, key, text));
                }

                parentPath = path;
                parentKey = key;
            }

            recordOwner?.Invoke(parentKey);
        }

        return nodes;
    }

    internal static IEnumerable<(string Key, LegacyCatalogLineEntry Entry)> DecodeNodes(
        IReadOnlyDictionary<string, LegacyScdBinaryNode> nodes, CancellationToken cancellationToken)
    {
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        var directories = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in nodes.Values)
            if (node.Parent.Length > 0) directories.Add(node.Parent);

        foreach (var (key, node) in nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chain = new Stack<string>();
            var visiting = new HashSet<string>(StringComparer.Ordinal);
            var current = key;
            while (current.Length > 0 && !paths.ContainsKey(current))
            {
                if (!visiting.Add(current) || !nodes.TryGetValue(current, out var ancestor))
                    throw new InvalidLegacyScdBinaryException("missing or cyclic parent");
                chain.Push(current);
                current = ancestor.Parent;
            }

            var path = current.Length == 0 ? "" : paths[current];
            while (chain.TryPop(out var next))
            {
                path = path.Length == 0 ? nodes[next].Text : path + "\\" + nodes[next].Text;
                paths[next] = path;
            }

            var entry = directories.Contains(key)
                ? new LegacyCatalogLineEntry(node.Text, null, true)
                : LegacyCatalogLine.Parse(node.Text);
            yield return (key, entry with
            {
                Path = node.Parent.Length == 0 ? entry.Path : paths[node.Parent] + "\\" + entry.Path
            });
        }
    }
}

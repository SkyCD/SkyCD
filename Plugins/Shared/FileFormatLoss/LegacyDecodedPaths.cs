using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using SkyCD.Plugin.EncodingProfiles;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Exceptions;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Parsing;

namespace SkyCD.FileFormats;

internal readonly record struct LegacyDecodedPath(string Path, int? SourceIndex, int? LineIndex = null);

internal static class LegacyDecodedPaths
{
    internal static IEnumerable<LegacyDecodedPath> Read(
        IReadOnlyList<LegacyRowEntry> rows, string formatId, CancellationToken cancellationToken) =>
        formatId.Equals("legacy-scd-binary", StringComparison.OrdinalIgnoreCase)
            ? ReadBinary(rows, cancellationToken)
            : ReadText(rows, rejectNull: formatId.Equals("legacy-scd", StringComparison.OrdinalIgnoreCase),
                cancellationToken);

    private static IEnumerable<LegacyDecodedPath> ReadText(
        IReadOnlyList<LegacyRowEntry> rows, bool rejectNull, CancellationToken cancellationToken)
    {
        LegacyCatalogLine.ValidateForWrite(rows.Select(row => (row.Path, row.SizeBytes)), cancellationToken);
        var encoding = Encoding.UTF8;
        for (var index = 0; index < rows.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = rows[index];
            var formatted = LegacyCatalogLine.Format(row.Path, row.SizeBytes);
            using var reader = new StringReader(encoding.GetString(encoding.GetBytes(formatted)));
            var lineIndex = 0;
            while (reader.ReadLine() is { } line)
            {
                var currentLine = lineIndex++;
                if (LegacyCatalogLine.IsIgnored(line))
                {
                    continue;
                }

                if (rejectNull && line.Contains('\0'))
                {
                    throw new InvalidLegacyScdBinaryException("unrecognized binary header");
                }

                yield return new LegacyDecodedPath(LegacyCatalogLine.ParseTextRecord(line.Trim()).Path, index, currentLine);
            }
        }
    }

    private static IEnumerable<LegacyDecodedPath> ReadBinary(
        IReadOnlyList<LegacyRowEntry> rows, CancellationToken cancellationToken)
    {
        var ownerKeys = new List<string>(rows.Count);
        var nodes = LegacyScdBinaryPaths.BuildNodes(rows.Select(row => (row.Path, row.SizeBytes)),
            cancellationToken, ownerKeys.Add);
        var owners = ownerKeys.Select((key, index) => (Key: key, Index: index))
            .ToLookup(owner => owner.Key, owner => owner.Index, StringComparer.Ordinal);
        var encodedNodes = new Dictionary<string, LegacyScdBinaryNode>(nodes.Count, StringComparer.Ordinal);
        var encoding = LegacyEncoding.Windows1252;
        foreach (var node in nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = encoding.GetBytes(node.Text);
            var text = encoding.GetString(bytes);
            // Generated keys are non-empty ASCII. Validate Text against the writer and reader's field limits.
            if (bytes.Length > ushort.MaxValue || text.Length == 0 || text.Contains('\0'))
            {
                throw new InvalidLegacyScdBinaryException("invalid encoded node text");
            }

            encodedNodes.Add(node.Key, node with { Text = text });
        }

        foreach (var (key, entry) in LegacyScdBinaryPaths.DecodeNodes(encodedNodes, cancellationToken))
        {
            if (!owners.Contains(key))
            {
                yield return new LegacyDecodedPath(entry.Path, null);
                continue;
            }

            foreach (var owner in owners[key])
            {
                yield return new LegacyDecodedPath(entry.Path, owner);
            }
        }
    }
}

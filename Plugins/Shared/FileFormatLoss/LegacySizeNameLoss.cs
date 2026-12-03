using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
#if SKYCD_APP_LEGACY_ENCODING
using SkyCD.App.EncodingProfiles;
#else
using SkyCD.Plugin.EncodingProfiles;
#endif
using SkyCD.Plugin.FileFormat.LegacySkyCD.Parsing;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.FileFormats;

internal sealed class LegacySizeNameLoss
{
    private int affected;
    private string? sample;

    public void AddPart(IEnumerable<Dictionary<string, object?>> rows, string formatId,
        CancellationToken cancellationToken)
    {
        try
        {
            var projected = LegacyRowPaths.Build(rows,
                omitCatalogLibraryRoot: formatId.Equals("legacy-cscd", StringComparison.OrdinalIgnoreCase),
                textFormat: !formatId.Equals("legacy-scd-binary", StringComparison.OrdinalIgnoreCase));
            var affectedOwners = new HashSet<int>();
            var sourceLines = new Dictionary<int, IReadOnlyList<string>>();
            string? partSample = null;
            foreach (var decoded in LegacyDecodedPaths.Read(projected, formatId, cancellationToken))
            {
                if (decoded.SourceIndex is not { } index)
                {
                    continue;
                }

                var original = projected[index].Path;
                var binary = formatId.Equals("legacy-scd-binary", StringComparison.OrdinalIgnoreCase);
                if (binary)
                {
                    var encoding = LegacyEncoding.Windows1252;
                    original = encoding.GetString(encoding.GetBytes(original));
                }

                if (!binary && !sourceLines.ContainsKey(index))
                {
                    sourceLines[index] = ReadLines(Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(original)));
                }

                var lineIndex = decoded.LineIndex ?? 0;
                var originalLine = binary ? original : lineIndex < sourceLines[index].Count ? sourceLines[index][lineIndex] : null;
                if ((decoded.GeneratedSizePrefixRetained ||
                     (originalLine is not null && ChangesSizePrefix(originalLine, decoded.Path))) && affectedOwners.Add(index))
                {
                    partSample ??= $"{DisplayPath(original)} → {DisplayPath(decoded.Path)}";
                }
            }

            affected += affectedOwners.Count;
            sample ??= partSample;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            // The writer reports invalid hierarchies and encodings separately.
        }
    }

    private static string DisplayPath(string path) => path.TrimEnd('\\')
        .Replace("\r", "\\r", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal);

    private static IReadOnlyList<string> ReadLines(string value)
    {
        using var reader = new StringReader(value);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    public FileFormatDataLossItem? CreateLossItem() => affected == 0 ? null :
        new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
            LegacyCaseLossNames.SizeShapedPath, affected, sample);

    private static bool ChangesSizePrefix(string original, string decoded)
    {
        var before = original.Trim().TrimEnd('\\');
        var after = decoded.Trim().TrimEnd('\\');
        var (normalizedBefore, beforePrefixes) = RemoveSizePrefixes(before);
        var (normalizedAfter, afterPrefixes) = RemoveSizePrefixes(after);
        return !string.Equals(before, after, StringComparison.Ordinal) &&
               !beforePrefixes.SequenceEqual(afterPrefixes) &&
               string.Equals(normalizedBefore, normalizedAfter, StringComparison.Ordinal);
    }

    private static (string Path, IReadOnlyList<int> PrefixCounts) RemoveSizePrefixes(string path)
    {
        var segments = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var prefixCounts = new List<int>();
        var normalizedSegments = new List<string>();
        for (var index = 0; index < segments.Length; index++)
        {
            var segment = segments[index].Trim();
            var count = 0;
            while (true)
            {
                var parsed = LegacyCatalogLine.Parse(segment);
                if (parsed.IsDirectory || string.Equals(parsed.Path, segment, StringComparison.Ordinal))
                {
                    break;
                }

                count++;
                segment = parsed.Path.Trim();
            }

            if (segment.Length > 0)
            {
                normalizedSegments.Add(segment);
            }

            prefixCounts.Add(count);
        }

        return (string.Join('\\', normalizedSegments), prefixCounts);
    }
}

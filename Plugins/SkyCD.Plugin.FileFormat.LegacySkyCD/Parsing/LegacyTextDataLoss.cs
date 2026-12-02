using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.FileFormats;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Models;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Plugin.FileFormat.LegacySkyCD.Parsing;

internal static class LegacyTextDataLoss
{
    internal static FileFormatDataLossAssessment Assess(FileFormatDataLossRequest request, bool preservesMediaKind = false)
    {
        var fieldLosses = FileFormatDataLossAssessmentBuilder.AssessEntries(request,
            FileFormatEntryFieldSupport.Kind | FileFormatEntryFieldSupport.Size);
        var items = fieldLosses.ToList();
        AddNameLoss(request, items);
        if (!preservesMediaKind)
        {
            var mediaEntries = request.Entries
                .Where(entry => string.Equals(entry.Kind, "Media", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            items.AddRange(FileFormatDataLossAssessmentBuilder.AssessEntries(
                request with { Entries = mediaEntries },
                FileFormatEntryFieldSupport.All & ~FileFormatEntryFieldSupport.Kind));
        }
        var affected = 0;
        string? sample = null;
        foreach (var entry in request.Entries)
        {
            if (entry.Size < 0 ||
                string.Equals(entry.Kind, "folder", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(entry.Kind, "media", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var size = LegacyScdSize.Format(entry.Size);
            if (LegacyScdSize.TryParse(size, out var restoredBytes) && restoredBytes == entry.Size)
            {
                continue;
            }

            affected++;
            sample ??= FormattableString.Invariant($"{entry.Name}: {entry.Size} bytes → {size.Trim()}");
        }

        if (affected > 0)
        {
            items.Add(new FileFormatDataLossItem(
                FileFormatDataLossCategories.Entries, "Size precision", affected, sample));
        }

        return new FileFormatDataLossAssessment(items);
    }

    private static void AddNameLoss(FileFormatDataLossRequest request, List<FileFormatDataLossItem> items)
    {
        var formatId = request.FormatId.ToLowerInvariant();
        var affected = 0;
        string? sample = null;
        foreach (var entry in request.Entries)
        {
            if (!LosesName(entry, formatId))
            {
                continue;
            }

            affected++;
            sample ??= QuoteName(entry.Name);
        }

        if (affected > 0)
        {
            items.Add(new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
                LegacyPathLossNames.ReservedPathSyntax, affected, sample));
        }
    }

    private static bool LosesName(FileFormatDataLossEntry entry, string formatId)
    {
        var name = entry.Name.AsSpan();
        if ((formatId is "legacy-scd" or "legacy-scd-binary") && name.Contains('\0'))
        {
            // The SCD writers reject these paths instead of attempting a lossy write.
            return false;
        }

        if (name.ContainsAny("/\\") || name.Trim().Length != name.Length)
        {
            return true;
        }

        if (formatId == "legacy-scd-binary")
        {
            // Binary nodes are length-prefixed. A line feed still breaks the size-prefix parser for a file.
            return name.Contains('\n') && entry.Size >= 0 &&
                !string.Equals(entry.Kind, "folder", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(entry.Kind, "media", StringComparison.OrdinalIgnoreCase);
        }

        return name.ContainsAny("\r\n");
    }

    private static string QuoteName(string name) =>
        "\"" + name.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\0", "\\0", StringComparison.Ordinal) + "\"";
}

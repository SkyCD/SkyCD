using System;
using System.Linq;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Plugin.FileFormat.LegacySkyCD.Models;

internal static class LegacyScdDataLoss
{
    public static FileFormatDataLossAssessment Assess(FileFormatDataLossRequest request)
    {
        var items = FileFormatDataLossAssessmentBuilder.AssessEntries(request,
            FileFormatEntryFieldSupport.Kind | FileFormatEntryFieldSupport.Size).ToList();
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
}

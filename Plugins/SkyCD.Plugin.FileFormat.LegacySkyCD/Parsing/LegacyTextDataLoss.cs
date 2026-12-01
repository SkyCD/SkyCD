using System;
using System.Linq;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Plugin.FileFormat.LegacySkyCD.Parsing;

internal static class LegacyTextDataLoss
{
    internal static FileFormatDataLossAssessment Assess(FileFormatDataLossRequest request)
    {
        var fieldLosses = FileFormatDataLossAssessmentBuilder.AssessEntries(request,
            FileFormatEntryFieldSupport.Kind | FileFormatEntryFieldSupport.Size);
        var mediaEntries = request.Entries
            .Where(entry => string.Equals(entry.Kind, "Media", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var kindLosses = FileFormatDataLossAssessmentBuilder.AssessEntries(
            request with { Entries = mediaEntries },
            FileFormatEntryFieldSupport.All & ~FileFormatEntryFieldSupport.Kind);
        return new FileFormatDataLossAssessment([.. fieldLosses, .. kindLosses]);
    }
}

using System.Collections.Generic;
using SkyCD.SDK.Scanning.Metadata.Suggestions;

namespace SkyCD.Presentation.MediaCache;

public sealed record MetadataProviderMatch(IMetadataSuggestionsCapability Provider,
    IReadOnlyList<MetadataSuggestion> Candidates)
{
    public MetadataSuggestion? AutomaticMatch =>
        Candidates is [{ CanApplyAutomatically: true } candidate]
            ? candidate : null;
}

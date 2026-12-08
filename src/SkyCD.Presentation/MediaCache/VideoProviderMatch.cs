using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Presentation.MediaCache;

public sealed record VideoProviderMatch(IOnlineMetadataSuggestionCapability Provider,
    IReadOnlyList<OnlineMetadataCandidate> Candidates)
{
    public OnlineMetadataCandidate? AutomaticMatch =>
        Provider.RequiresAnimeClassification && Candidates is [{ IsExactTitleMatch: true } candidate]
            ? candidate : null;
}

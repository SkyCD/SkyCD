using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Presentation.MediaCache;

public sealed record VideoProviderMatch(IOnlineMetadataSuggestionCapability Provider,
    IReadOnlyList<OnlineMetadataCandidate> Candidates)
{
    public OnlineMetadataCandidate? AutomaticMatch =>
        Candidates is [{ CanApplyAutomatically: true } candidate]
            ? candidate : null;
}

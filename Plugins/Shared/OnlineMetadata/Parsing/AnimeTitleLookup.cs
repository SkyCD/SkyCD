using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Networking;

namespace SkyCD.Plugin.OnlineMetadata.Parsing;

internal static class AnimeTitleLookup
{
    public static bool HasAnimeClassification(IReadOnlyDictionary<string, string> properties) =>
        bool.TryParse(properties.GetValueOrDefault("IsAnime"), out var classified) ? classified
            : HasAnimeLabel(properties.GetValueOrDefault("Type")) || HasAnimeLabel(properties.GetValueOrDefault("Genre"));

    private static bool HasAnimeLabel(string? value) =>
        value?.Split([',', ';', '|'], StringSplitOptions.TrimEntries)
            .Contains("Anime", StringComparer.OrdinalIgnoreCase) == true;

    public static async Task<IReadOnlyList<OnlineMetadataCandidate>> SearchAsync(IHttpClient http,
        Uri searchUrl, string title, string[] hosts, Func<Uri, string?> readId, CancellationToken cancellationToken)
    {
        var candidates = await TitleLookup.SearchAsync(http, searchUrl, title, hosts, readId, cancellationToken)
            .ConfigureAwait(false);
        return candidates is [{ IsExactTitleMatch: true } candidate]
            ? [candidate with { CanApplyAutomatically = true }] : candidates;
    }
}

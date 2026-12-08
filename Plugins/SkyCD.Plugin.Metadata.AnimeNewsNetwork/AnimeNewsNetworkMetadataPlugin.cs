using System;
using System.Collections.Generic;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.Plugin.Metadata.AnimeNewsNetwork.Parsing;
using SkyCD.Plugin.OnlineMetadata.Parsing;

namespace SkyCD.Plugin.Metadata.AnimeNewsNetwork;

/// <summary>Fetches an explicitly identified Anime News Network encyclopedia record and reads its structured data and profile table.</summary>
public sealed class AnimeNewsNetworkMetadataPlugin : IOnlineMetadataSuggestionCapability
{
    /// <summary>Stable source id shared with saved GenDesc settings and template variables.</summary>
    public const string SourceIdValue = "ann";

    private static readonly string[] Hosts = ["animenewsnetwork.com"];

    private readonly IHttpClient http;

    public AnimeNewsNetworkMetadataPlugin(IHttpClient http) =>
        this.http = http ?? throw new ArgumentNullException(nameof(http));

    public string SourceId => SourceIdValue;

    public string DisplayName => "Anime News Network";

    public IReadOnlyList<string> KnownHosts => Hosts;

    public string ProviderIdProperty => "AnimeNewsNetworkId";

    public Task<IReadOnlyList<OnlineMetadataCandidate>> SuggestAsync(string fileName,
        IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
    {
        var title = TitleLookup.ReadSuggestionTitle(fileName, properties);
        if (ReadStoredId(properties.GetValueOrDefault("ScannedAnimeNewsNetworkId")) is { } scannedId)
            return Task.FromResult<IReadOnlyList<OnlineMetadataCandidate>>([new(scannedId, title, null, false)]);

        if (string.IsNullOrWhiteSpace(title) || !AnimeTitleLookup.HasAnimeClassification(properties))
            return Task.FromResult<IReadOnlyList<OnlineMetadataCandidate>>([]);

        var query = Uri.EscapeDataString(title);
        return AnimeTitleLookup.SearchAsync(http, new Uri($"https://www.animenewsnetwork.com/encyclopedia/search/name?q={query}"), title,
            Hosts, static uri => uri.AbsolutePath == "/encyclopedia/anime.php" ? System.Web.HttpUtility.ParseQueryString(uri.Query)["id"] : null, cancellationToken);
    }

    internal string? ResolveUrl(MetadataTarget target, IDictionary<string, string>? properties = null)
    {
        if (target.Kind == MetadataTargetKind.Url && TitleLookup.IsDetailUrl(target.Value, Hosts, GetDetailUrl))
            return target.Value;
        if ((ReadStoredId(properties, "AnimeNewsNetworkId") ?? ReadStoredId(properties, "ScannedAnimeNewsNetworkId")) is { } id)
            return $"https://www.animenewsnetwork.com/encyclopedia/anime.php?id={id}";
        return null;
    }

    internal void Parse(string body, Dictionary<string, string> facts) => AnimeNewsNetworkPageParser.Parse(body, facts);

    public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, string> properties,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!properties.TryGetValue("ContentType", out var value) ||
            !MediaTypeHeaderValue.TryParse(value, out var contentType) ||
            contentType.MediaType is not { } mediaType ||
            !mediaType.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ||
            mediaType.AsSpan("video/".Length).Contains('*'))
        {
            return Task.FromResult(MetadataGatheringResult.Failure(SourceId, null,
                "the source requires a video file with a resolved MIME type"));
        }

        return TitleLookup.GatherAsync(http, SourceId, ResolveUrl(target, properties),
            null, Hosts, GetDetailUrl,
            Parse, cancellationToken);
    }

    private static string? ReadStoredId(IDictionary<string, string>? properties, string key)
    {
        return properties?.TryGetValue(key, out var value) == true ? ReadStoredId(value) : null;
    }

    private static string? ReadStoredId(string? value)
    {
        var id = value?.Trim();
        return TitleLookup.IsNumericId(id) && id!.TrimStart('0').Length > 0 ? id : null;
    }

    private static string? GetDetailUrl(Uri uri)
    {
        var path = uri.AbsolutePath.ToLowerInvariant();
        if (path is not ("/encyclopedia/anime.php" or "/encyclopedia/manga.php")) return null;

        var id = System.Web.HttpUtility.ParseQueryString(uri.Query)["id"];
        return TitleLookup.IsNumericId(id) ? $"https://www.animenewsnetwork.com{path}?id={id}" : null;
    }
}

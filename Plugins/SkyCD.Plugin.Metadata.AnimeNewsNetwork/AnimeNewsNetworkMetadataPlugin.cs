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

/// <summary>
/// Looks anime entries up on the Anime News Network encyclopedia. A pasted <c>anime.php?id=</c> URL is fetched
/// directly; otherwise the encyclopedia search is queried. It uses the shared meta/JSON-LD extraction plus
/// ANN's two-column profile table, whose label rows give type, episodes, runtime, studio and staff.
/// </summary>
public sealed class AnimeNewsNetworkMetadataPlugin : IOnlineMetadataSourceCapability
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

    internal string? ResolveUrl(OnlineMetadataRequest request)
    {
        if (TitleLookup.IsDetailUrl(request.Url, Hosts, GetDetailUrl)) return request.Url;
        if ((ReadStoredId(request, "AnimeNewsNetworkId") ?? ReadStoredId(request, "ScannedAnimeNewsNetworkId")) is { } id)
            return $"https://www.animenewsnetwork.com/encyclopedia/anime.php?id={id}";
        // Catalog enrichment uses confirmed identifiers. Explicit title requests remain available.
        if (request.Properties.ContainsKey("FileName")) return null;
        if (!string.IsNullOrWhiteSpace(request.Query))
            return $"https://www.animenewsnetwork.com/encyclopedia/search/name?q={Uri.EscapeDataString(request.Query.Trim())}";
        return null;
    }

    internal void Parse(string body, Dictionary<string, string> facts) => AnimeNewsNetworkPageParser.Parse(body, facts);

    public Task<OnlineMetadataResult> FetchAsync(OnlineMetadataRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!MediaTypeHeaderValue.TryParse(request.File?.ContentType, out var contentType) ||
            contentType.MediaType is not { } mediaType ||
            !mediaType.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ||
            mediaType.AsSpan("video/".Length).Contains('*'))
        {
            return Task.FromResult(OnlineMetadataResult.Failure(SourceId, null,
                "the source requires a video file with a resolved MIME type"));
        }

        return TitleLookup.FetchAsync(http, SourceId, ResolveUrl(request), request.Query, Hosts, GetDetailUrl,
            Parse, cancellationToken);
    }

    private static string? ReadStoredId(OnlineMetadataRequest request, string key)
    {
        if (!request.Properties.TryGetValue(key, out var value)) return null;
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

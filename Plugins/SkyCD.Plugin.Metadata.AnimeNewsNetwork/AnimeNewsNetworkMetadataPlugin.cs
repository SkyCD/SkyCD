using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.Plugin.Metadata.AnimeNewsNetwork.Parsing;
using SkyCD.Plugin.OnlineMetadata.Models;
using SkyCD.Plugin.OnlineMetadata.Parsing;
using SkyCD.Plugin.OnlineMetadata.Sources;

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

    private readonly IWebFetcher fetcher;

    public AnimeNewsNetworkMetadataPlugin(IHttpClient httpClient) : this(new HttpWebFetcher(httpClient))
    {
    }

    internal AnimeNewsNetworkMetadataPlugin(IWebFetcher fetcher) =>
        this.fetcher = fetcher ?? throw new ArgumentNullException(nameof(fetcher));

    public string SourceId => SourceIdValue;

    public string DisplayName => "Anime News Network";

    public IReadOnlyList<string> KnownHosts => Hosts;

    internal string? ResolveUrl(OnlineMetadataRequest request)
    {
        if (TitleLookup.IsDetailUrl(request.Url, Hosts, GetDetailUrl)) return request.Url;
        if (!string.IsNullOrWhiteSpace(request.Query))
            return $"https://www.animenewsnetwork.com/encyclopedia/search/name?q={Uri.EscapeDataString(request.Query.Trim())}";
        return null;
    }

    internal void Parse(string body, DescriptionFacts facts) => AnimeNewsNetworkPageParser.Parse(body, facts);

    public Task<OnlineMetadataResult> FetchAsync(OnlineMetadataRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return TitleLookup.FetchAsync(fetcher, SourceId, ResolveUrl(request), request.Query, Hosts, GetDetailUrl,
            Parse, cancellationToken);
    }

    private static string? GetDetailUrl(Uri uri)
    {
        var path = uri.AbsolutePath.ToLowerInvariant();
        if (path is not ("/encyclopedia/anime.php" or "/encyclopedia/manga.php")) return null;

        var id = System.Web.HttpUtility.ParseQueryString(uri.Query)["id"];
        return TitleLookup.IsNumericId(id) ? $"https://www.animenewsnetwork.com{path}?id={id}" : null;
    }
}

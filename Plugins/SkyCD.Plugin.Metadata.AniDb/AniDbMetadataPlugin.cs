using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.Plugin.Metadata.AniDb.Parsing;
using SkyCD.Plugin.OnlineMetadata.Models;
using SkyCD.Plugin.OnlineMetadata.Parsing;
using SkyCD.Plugin.OnlineMetadata.Sources;

namespace SkyCD.Plugin.Metadata.AniDb;

/// <summary>
/// Looks anime entries up on AniDB. A pasted <c>/anime/...</c> URL is fetched directly; otherwise the site
/// search is queried. It combines the shared JSON-LD / Open Graph extraction with AniDB's infobox definition
/// list, which carries type, episodes, runtime, studio and staff that the structured data often omits.
/// </summary>
public sealed class AniDbMetadataPlugin : IOnlineMetadataSourceCapability
{
    /// <summary>Stable source id shared with saved GenDesc settings and template variables.</summary>
    public const string SourceIdValue = "anidb";

    private static readonly string[] Hosts = ["anidb.net", "anidb.info"];

    private readonly IWebFetcher fetcher;

    public AniDbMetadataPlugin(IHttpClient httpClient) : this(new HttpWebFetcher(httpClient))
    {
    }

    internal AniDbMetadataPlugin(IWebFetcher fetcher) =>
        this.fetcher = fetcher ?? throw new ArgumentNullException(nameof(fetcher));

    public string SourceId => SourceIdValue;

    public string DisplayName => "AniDB";

    public IReadOnlyList<string> KnownHosts => Hosts;

    internal string? ResolveUrl(OnlineMetadataRequest request)
    {
        if (TitleLookup.IsDetailUrl(request.Url, Hosts, GetDetailUrl)) return request.Url;
        if (!string.IsNullOrWhiteSpace(request.Query))
            return $"https://anidb.net/search/?q={Uri.EscapeDataString(request.Query.Trim())}";
        return null;
    }

    internal void Parse(string body, DescriptionFacts facts) => AniDbPageParser.Parse(body, facts);

    public Task<OnlineMetadataResult> FetchAsync(OnlineMetadataRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return TitleLookup.FetchAsync(fetcher, SourceId, ResolveUrl(request), request.Query, Hosts, GetDetailUrl,
            Parse, cancellationToken);
    }

    private static string? GetDetailUrl(Uri uri) =>
        TitleLookup.ReadNumericPathId(uri, "/anime/") is { } id
            ? $"https://anidb.net/anime/{id}"
            : null;
}

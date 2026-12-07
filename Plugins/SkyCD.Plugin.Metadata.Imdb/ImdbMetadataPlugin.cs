using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.Plugin.Metadata.Imdb.Parsing;
using SkyCD.Plugin.OnlineMetadata.Models;
using SkyCD.Plugin.OnlineMetadata.Parsing;
using SkyCD.Plugin.OnlineMetadata.Sources;

namespace SkyCD.Plugin.Metadata.Imdb;

/// <summary>
/// Looks film and series entries up on IMDb. A pasted <c>/title/tt...</c> URL is fetched directly; otherwise the
/// title search endpoint is queried. Facts come primarily from the embedded JSON-LD and Open Graph data IMDb
/// serves, with a light genre-anchor pass layered on when those are absent.
/// </summary>
public sealed class ImdbMetadataPlugin : IOnlineMetadataSourceCapability
{
    /// <summary>Stable source id shared with saved GenDesc settings and template variables.</summary>
    public const string SourceIdValue = "imdb";

    private static readonly string[] Hosts = ["imdb.com"];

    private readonly IWebFetcher fetcher;

    public ImdbMetadataPlugin(IHttpClient httpClient) : this(new HttpWebFetcher(httpClient))
    {
    }

    internal ImdbMetadataPlugin(IWebFetcher fetcher) =>
        this.fetcher = fetcher ?? throw new ArgumentNullException(nameof(fetcher));

    public string SourceId => SourceIdValue;

    public string DisplayName => "IMDb";

    public IReadOnlyList<string> KnownHosts => Hosts;

    internal string? ResolveUrl(OnlineMetadataRequest request)
    {
        if (TitleLookup.IsDetailUrl(request.Url, Hosts, GetDetailUrl)) return request.Url;
        if (!string.IsNullOrWhiteSpace(request.Query))
            return $"https://www.imdb.com/find/?q={Uri.EscapeDataString(request.Query.Trim())}&s=tt";
        return null;
    }

    internal void Parse(string body, DescriptionFacts facts) => ImdbPageParser.Parse(body, facts);

    public Task<OnlineMetadataResult> FetchAsync(OnlineMetadataRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return TitleLookup.FetchAsync(fetcher, SourceId, ResolveUrl(request), request.Query, Hosts, GetDetailUrl,
            Parse, cancellationToken);
    }

    private static string? GetDetailUrl(Uri uri) =>
        TitleLookup.ReadNumericPathId(uri, "/title/tt") is { } id
            ? $"https://www.imdb.com/title/tt{id}/"
            : null;
}

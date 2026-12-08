using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.Plugin.Metadata.Imdb.Parsing;
using SkyCD.Plugin.OnlineMetadata.Parsing;

namespace SkyCD.Plugin.Metadata.Imdb;

/// <summary>
/// Looks film and series entries up on IMDb by detail URL, stored IMDb ID, or title search.
/// Facts come primarily from the embedded JSON-LD and Open Graph data IMDb
/// serves, with a light genre-anchor pass layered on when those are absent.
/// </summary>
public sealed class ImdbMetadataPlugin : IOnlineMetadataSourceCapability
{
    /// <summary>Stable source id shared with saved GenDesc settings and template variables.</summary>
    public const string SourceIdValue = "imdb";

    private static readonly string[] Hosts = ["imdb.com"];

    private readonly IHttpClient http;

    public ImdbMetadataPlugin(IHttpClient http) =>
        this.http = http ?? throw new ArgumentNullException(nameof(http));

    public string SourceId => SourceIdValue;

    public string DisplayName => "IMDb";

    public IReadOnlyList<string> KnownHosts => Hosts;

    internal string? ResolveUrl(OnlineMetadataRequest request)
    {
        if (TitleLookup.IsDetailUrl(request.Url, Hosts, GetDetailUrl)) return request.Url;
        if (request.SourceIdentifiers?.TryGetValue(SourceIdValue, out var storedId) == true &&
            ResolveStoredId(storedId) is { } id)
            return $"https://www.imdb.com/title/tt{id}/";
        if (!string.IsNullOrWhiteSpace(request.Query))
            return $"https://www.imdb.com/find/?q={Uri.EscapeDataString(request.Query.Trim())}&s=tt";
        return null;
    }

    internal void Parse(string body, Dictionary<string, string> facts) => ImdbPageParser.Parse(body, facts);

    public Task<OnlineMetadataResult> FetchAsync(OnlineMetadataRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return TitleLookup.FetchAsync(http, SourceId, ResolveUrl(request), request.Query, Hosts, GetDetailUrl,
            Parse, cancellationToken);
    }

    private static string? ResolveStoredId(string? value)
    {
        var id = value?.Trim();
        if (id?.StartsWith("tt", StringComparison.OrdinalIgnoreCase) == true) id = id[2..];
        return TitleLookup.IsNumericId(id) && id!.TrimStart('0').Length > 0 ? id.PadLeft(7, '0') : null;
    }

    private static string? GetDetailUrl(Uri uri) =>
        TitleLookup.ReadNumericPathId(uri, "/title/tt") is { } id
            ? $"https://www.imdb.com/title/tt{id}/"
            : null;
}

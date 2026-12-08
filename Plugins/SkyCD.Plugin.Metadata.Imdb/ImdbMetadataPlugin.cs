using System;
using System.Collections.Generic;
using System.Net.Http.Headers;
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
public sealed class ImdbMetadataPlugin : IOnlineMetadataSearchCapability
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

    public string ProviderIdProperty => "ImdbId";

    public bool RequiresAnimeClassification => false;

    public Task<IReadOnlyList<OnlineMetadataCandidate>> SearchAsync(OnlineMetadataSearchRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
            return Task.FromResult<IReadOnlyList<OnlineMetadataCandidate>>([]);

        var query = Uri.EscapeDataString(request.Title.Trim());
        return TitleLookup.SearchAsync(http, new Uri($"https://www.imdb.com/find/?q={query}&s=tt"), request.Title,
            Hosts, static uri => TitleLookup.ReadNumericPathId(uri, "/title/tt"), cancellationToken);
    }

    internal string? ResolveUrl(MetadataTarget target, IDictionary<string, string>? properties = null)
    {
        if (target.Kind == MetadataTargetKind.Url && TitleLookup.IsDetailUrl(target.Value, Hosts, GetDetailUrl))
            return target.Value;
        if ((ReadStoredId(properties, "ImdbId") ?? ReadStoredId(properties, "ScannedImdbId") ??
             ReadStoredId(properties, "SeriesImdbId")) is { } id)
            return $"https://www.imdb.com/title/tt{id}/";
        // Catalog enrichment uses confirmed identifiers. Explicit title requests remain available.
        if (properties?.ContainsKey("FileName") == true) return null;
        var query = TitleLookup.ReadQuery(target, properties);
        if (!string.IsNullOrWhiteSpace(query))
            return $"https://www.imdb.com/find/?q={Uri.EscapeDataString(query.Trim())}&s=tt";
        return null;
    }

    internal void Parse(string body, Dictionary<string, string> facts) => ImdbPageParser.Parse(body, facts);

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
            TitleLookup.ReadQuery(target, properties), Hosts, GetDetailUrl,
            Parse, cancellationToken);
    }

    private static string? ReadStoredId(IDictionary<string, string>? properties, string key)
    {
        if (properties?.TryGetValue(key, out var value) != true) return null;
        var id = value?.Trim();
        if (id?.StartsWith("tt", StringComparison.OrdinalIgnoreCase) == true) id = id[2..];
        return TitleLookup.IsNumericId(id) && id!.TrimStart('0').Length > 0 ? id.PadLeft(7, '0') : null;
    }

    private static string? GetDetailUrl(Uri uri) =>
        TitleLookup.ReadNumericPathId(uri, "/title/tt") is { } id
            ? $"https://www.imdb.com/title/tt{id}/"
            : null;
}

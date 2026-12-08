using System;
using System.Collections.Generic;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.Plugin.Metadata.AniDb.Parsing;
using SkyCD.Plugin.OnlineMetadata.Parsing;

namespace SkyCD.Plugin.Metadata.AniDb;

/// <summary>
/// Looks anime entries up on AniDB. A pasted <c>/anime/...</c> URL is fetched directly; otherwise the site
/// search is queried. It combines the shared JSON-LD / Open Graph extraction with AniDB's infobox definition
/// list, which carries type, episodes, runtime, studio and staff that the structured data often omits.
/// </summary>
public sealed class AniDbMetadataPlugin : IMetadataGatherer
{
    /// <summary>Stable source id shared with saved GenDesc settings and template variables.</summary>
    public const string SourceIdValue = "anidb";

    private static readonly string[] Hosts = ["anidb.net", "anidb.info"];

    private readonly IHttpClient http;

    public AniDbMetadataPlugin(IHttpClient http) =>
        this.http = http ?? throw new ArgumentNullException(nameof(http));

    public string SourceId => SourceIdValue;

    public string DisplayName => "AniDB";

    public IReadOnlyList<string> KnownHosts => Hosts;

    internal string? ResolveUrl(MetadataTarget target, IDictionary<string, string>? properties = null)
    {
        if (target.Kind == MetadataTargetKind.Url && TitleLookup.IsDetailUrl(target.Value, Hosts, GetDetailUrl))
            return target.Value;
        if ((ReadStoredId(properties, "AniDbId") ?? ReadStoredId(properties, "ScannedAniDbId")) is { } id)
            return $"https://anidb.net/anime/{id}";
        // Catalog enrichment uses confirmed identifiers. Explicit title requests remain available.
        if (properties?.ContainsKey("FileName") == true) return null;
        var query = TitleLookup.ReadQuery(target, properties);
        if (!string.IsNullOrWhiteSpace(query))
            return $"https://anidb.net/search/?q={Uri.EscapeDataString(query.Trim())}";
        return null;
    }

    internal void Parse(string body, Dictionary<string, string> facts) => AniDbPageParser.Parse(body, facts);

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
        return TitleLookup.IsNumericId(id) && id!.TrimStart('0').Length > 0 ? id : null;
    }

    private static string? GetDetailUrl(Uri uri) =>
        TitleLookup.ReadNumericPathId(uri, "/anime/") is { } id
            ? $"https://anidb.net/anime/{id}"
            : null;
}

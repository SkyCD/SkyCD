using System;
using System.Collections.Generic;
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
        if (properties?.TryGetValue("AniDbId", out var id) == true && TitleLookup.IsNumericId(id))
            return $"https://anidb.net/anime/{id}";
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
        return TitleLookup.GatherAsync(http, SourceId, ResolveUrl(target, properties),
            TitleLookup.ReadQuery(target, properties), Hosts, GetDetailUrl,
            Parse, cancellationToken);
    }

    private static string? GetDetailUrl(Uri uri) =>
        TitleLookup.ReadNumericPathId(uri, "/anime/") is { } id
            ? $"https://anidb.net/anime/{id}"
            : null;
}

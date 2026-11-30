using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.MediaLookup.Parsing;
using SkyCD.Plugin.Metadata.MediaLookup.Sources;
using SkyCD.Plugin.OnlineMetadata.Models;
using SkyCD.Plugin.OnlineMetadata.Sources;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Metadata.MediaLookup;

public sealed class MusicBrainzMetadataPlugin : IOnlineMetadataSourceCapability
{
    private static readonly IWebFetcher DefaultFetcher = new RateLimitedWebFetcher(new HttpWebFetcher());
    private readonly IWebFetcher fetcher;

    public MusicBrainzMetadataPlugin() : this(DefaultFetcher) { }

    internal MusicBrainzMetadataPlugin(IWebFetcher fetcher) => this.fetcher = fetcher;

    public string SourceId => "musicbrainz";
    public string DisplayName => "MusicBrainz";
    public IReadOnlyList<string> KnownHosts => ["musicbrainz.org"];

    public async Task<OnlineMetadataResult> FetchAsync(OnlineMetadataRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var query = TaggedMediaQuery.Parse(request.Query);
            if (query is null) return OnlineMetadataResult.Failure(SourceId, null, "Missing music metadata.");
            var hasId = Guid.TryParseExact(query.Identifier, "D", out var id) && id != Guid.Empty;
            if (!hasId && (string.IsNullOrWhiteSpace(query.Title) || string.IsNullOrWhiteSpace(query.Creator)))
                return OnlineMetadataResult.Failure(SourceId, null, "Missing recording ID or title and artist.");

            var url = hasId
                ? $"https://musicbrainz.org/ws/2/recording/{id:D}?inc=artist-credits&fmt=json"
                : $"https://musicbrainz.org/ws/2/recording?query={Uri.EscapeDataString(
                    $"recording:{Quoted(query.Title!)} AND artist:{Quoted(query.Creator!)}")}&limit=25&fmt=json";
            using var json = JsonDocument.Parse(await fetcher.GetStringAsync(url, cancellationToken).ConfigureAwait(false));
            var candidates = hasId
                ? new[] { json.RootElement }.Where(row => Guid.TryParse(LookupJson.Text(row, "id"), out var found) && found == id)
                : LookupJson.CompleteResults(json.RootElement, "count", "recordings")
                    .Where(row => LookupJson.Same(LookupJson.Text(row, "title"), query.Title) &&
                        LookupJson.Same(Artist(row), query.Creator));
            var recordings = candidates.Where(row => Guid.TryParse(LookupJson.Text(row, "id"), out _))
                .DistinctBy(row => LookupJson.Text(row, "id")).Take(2).ToArray();
            if (recordings.Length != 1 || LookupJson.Text(recordings[0], "title") is not { Length: > 0 } title)
                return OnlineMetadataResult.Failure(SourceId, null, "No unique recording match.");

            var recording = recordings[0];
            var recordingId = LookupJson.Text(recording, "id")!;
            var artist = Artist(recording);
            var facts = new Dictionary<string, string> { ["Title"] = title, ["MusicBrainzRecordingId"] = recordingId };
            if (!string.IsNullOrWhiteSpace(artist)) facts["Artist"] = artist;
            return OnlineMetadataResult.Success(SourceId, $"https://musicbrainz.org/recording/{recordingId}", facts);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return OnlineMetadataResult.Failure(SourceId, null, exception.GetType().Name);
        }
    }

    private static string Quoted(string value) =>
        "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private static string? Artist(JsonElement recording) =>
        recording.ValueKind == JsonValueKind.Object && recording.TryGetProperty("artist-credit", out var credits) &&
        credits.ValueKind == JsonValueKind.Array
            ? string.Concat(credits.EnumerateArray().Select(credit =>
                CreditName(credit) + LookupJson.Text(credit, "joinphrase"))).Trim()
            : null;

    private static string? CreditName(JsonElement credit) => LookupJson.Text(credit, "name") ??
        (credit.ValueKind == JsonValueKind.Object && credit.TryGetProperty("artist", out var artist)
            ? LookupJson.Text(artist, "name")
            : null);
}

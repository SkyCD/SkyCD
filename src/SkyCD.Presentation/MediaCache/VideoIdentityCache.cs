using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Presentation.MediaCache;

internal static class VideoIdentityCache
{
    internal const string Capability = "video-identity";
    internal const string IdentitySourceId = "opensubtitles";
    private const string Schema = "skycd.video-identity.opensubtitles";
    private const string MatchKey = "Match";
    private static readonly Regex EpisodePattern = new(
        @"^(?<series>.+?)[ ._-]+(?:S\d{1,3}E\d{1,4}|\d{1,3}x\d{1,4})(?:$|[ ._-])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static bool IsEpisode(string title) => EpisodePattern.IsMatch(title);

    internal static async Task<VideoMatch?> ResolveAsync(IMediaCacheStore store,
        CatalogDocument entry, string fingerprint, string? contentType, ICatalogOnlineMetadataService sources, TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        if (!IsVideoFile(entry, contentType)) return null;

        var existing = ReadMatch(store.GetRecord(RecordId(fingerprint)));
        if (existing is not null) return existing;

        if (!sources.SourceIds.Contains(IdentitySourceId, StringComparer.OrdinalIgnoreCase) ||
            !entry.Properties.TryGetValue(KnownPropertyKeys.FullName, out var sourcePath) ||
            sourcePath?.ToString() is not { } path || !Path.IsPathFullyQualified(path))
        {
            return null;
        }

        using var file = new OnlineMetadataFileSource(path, entry.Size);
        using var input = new MetadataGatheringInput(path, file) { MimeType = contentType };
        var run = await sources.FetchAsync([IdentitySourceId], MetadataTarget.FilePath(path), "en",
            new Dictionary<string, string>(), timeout, cancellationToken, input)
            .ConfigureAwait(false);
        if (ReadId(run.Facts, "ImdbId") is not { } episodeOrMovieId ||
            !run.Facts.TryGetValue("Title", out var title) || string.IsNullOrWhiteSpace(title))
        {
            return null;
        }
        var match = new VideoMatch(episodeOrMovieId, ReadId(run.Facts, "SeriesImdbId"), title);

        var now = DateTimeOffset.UtcNow;
        var value = CatalogDescriptionService.TextValue(MatchKey, JsonSerializer.Serialize(match));
        var captured = new MediaCacheRecord
        {
            Id = RecordId(fingerprint),
            EntryId = entry.Id,
            Fingerprint = fingerprint,
            PluginId = MediaCacheRecord.HostPluginId,
            PluginVersion = "1",
            Capability = Capability,
            SchemaId = Schema,
            SchemaVersion = 1,
            State = MediaCacheRecordState.Captured,
            CapturedAtUtc = now,
            LastUsedAtUtc = now,
            Metadata = [value],
            SchemaFields = [new MediaMetadataFieldRecord { Key = value.Key, Type = value.Type }]
        };
        store.Save(new MediaCachePayload(captured.WithRecalculatedSizes()));
        return match;
    }

    internal static int? FindNeighborSeries(IMediaCacheStore store, CatalogDocument entry,
        string? contentType, IReadOnlyList<CatalogDocument> catalog)
    {
        if (!IsVideoFile(entry, contentType) || string.IsNullOrWhiteSpace(entry.ParentId)) return null;
        var series = SeriesName(entry);
        if (series is null) return null;

        var episodeIds = new HashSet<int>();
        int? seriesId = null;
        foreach (var sibling in catalog.Where(candidate => candidate.ParentId == entry.ParentId &&
                     candidate.Id != entry.Id && string.Equals(SeriesName(candidate), series, StringComparison.Ordinal)))
        {
            var records = store.GetRecordsForEntry(sibling.Id);
            if (!records.Any(record => record.Capability == Capability)) continue;
            var fingerprint = MediaSourceFingerprint.ForCatalogEntry(sibling, catalog);
            var match = ReadMatch(records.FirstOrDefault(record => record.Id == RecordId(fingerprint)));
            if (match?.SeriesImdbId is not { } id) continue;
            if (seriesId is not null && seriesId != id) return null;
            seriesId = id;
            episodeIds.Add(match.ImdbId);
        }

        // Neighboring episodes establish a series ID. Only a direct match can establish an episode ID.
        return episodeIds.Count >= 2 ? seriesId : null;
    }

    private static bool IsVideoFile(CatalogDocument entry, string? contentType) =>
        entry.Type == CatalogDocumentType.File &&
        contentType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true;

    private static string? SeriesName(CatalogDocument entry)
    {
        var match = EpisodePattern.Match(entry.Name);
        return match.Success
            ? string.Join(' ', match.Groups["series"].Value.Split([' ', '.', '_', '-'],
                StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant()
            : null;
    }

    private static string RecordId(string fingerprint) =>
        MediaCacheRecord.CreateId(fingerprint, MediaCacheRecord.HostPluginId, "1", Capability, Schema, 1);

    private static int? ReadId(IReadOnlyDictionary<string, string> facts, string name) =>
        facts.TryGetValue(name, out var value) &&
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    private static VideoMatch? ReadMatch(MediaCacheRecord? record)
    {
        if (record is not { State: MediaCacheRecordState.Captured } ||
            CatalogDescriptionService.ReadValue(record, MatchKey) is not { } cached)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<VideoMatch>(cached);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal sealed record VideoMatch(int ImdbId, int? SeriesImdbId, string Title);
}

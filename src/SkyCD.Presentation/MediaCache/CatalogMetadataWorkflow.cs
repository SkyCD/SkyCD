using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.Media;
using static SkyCD.Presentation.MediaCache.CatalogDescriptionService;

namespace SkyCD.Presentation.MediaCache;

/// <summary>Looks up provider metadata and persists facts for the current catalog entry snapshot.</summary>
public sealed class CatalogMetadataWorkflow
{
    public static readonly TimeSpan DefaultOnlineMetadataTimeout = TimeSpan.FromSeconds(10);

    private readonly CatalogDocumentRepository repository;
    private readonly IMediaCacheStore store;
    private readonly IOnlineMetadataService sources;
    private readonly TimeSpan onlineMetadataTimeout;

    public CatalogMetadataWorkflow(CatalogDocumentRepository repository, IMediaCacheStore store,
        IOnlineMetadataService sources, TimeSpan? onlineMetadataTimeout = null)
    {
        this.repository = repository;
        this.store = store;
        this.sources = sources;
        this.onlineMetadataTimeout = onlineMetadataTimeout ?? DefaultOnlineMetadataTimeout;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(this.onlineMetadataTimeout, TimeSpan.Zero);
    }

    public bool IsAvailable => sources.SourceIds.Count > 0;

    public async Task EnrichAsync(string entryId, CancellationToken cancellationToken, bool preserveMissingFacts = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsAvailable || repository.Get(entryId) is not { } entry)
        {
            return;
        }

        var contentType = FileMimeTypeResolver.Resolve(entry);
        FileMimeTypeResolver.SaveResolvedType(repository, entry, contentType);
        var fingerprint = MediaSourceFingerprint.ForCatalogEntry(entry, repository.GetAll());
        var run = await GatherOnlineMetadataAsync(entry, fingerprint, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        SaveOnlineMetadata(entryId, fingerprint, run, DateTimeOffset.UtcNow, preserveMissingFacts);
    }

    private async Task<OnlineMetadataRun> GatherOnlineMetadataAsync(CatalogDocument entry, string fingerprint,
        CancellationToken cancellationToken)
    {
        var contentType = FileMimeTypeResolver.Resolve(entry);
        var match = await VideoIdentityCache.ResolveAsync(store, entry, fingerprint, contentType, sources,
            onlineMetadataTimeout, cancellationToken).ConfigureAwait(false);

        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in store.GetRecordsForEntry(entry.Id).Where(record =>
                     record.Fingerprint == fingerprint && record.State == MediaCacheRecordState.Captured &&
                     record.PluginId != MediaCacheRecord.HostPluginId &&
                     !CatalogDescriptionService.IsGeneratedDescriptionRecord(record))
                     .OrderByDescending(record => record.Priority).ThenBy(record => record.Id, StringComparer.Ordinal))
        {
            foreach (var field in record.Metadata)
            {
                if (field.GetPayload() is { } value &&
                    Convert.ToString(value, CultureInfo.InvariantCulture) is { Length: > 0 } text)
                {
                    properties.TryAdd(field.Key, text);
                }
            }
        }

        properties["FileName"] = entry.Name;
        foreach (var key in new[] { "ImdbId", "ScannedImdbId", "AniDbId", "ScannedAniDbId",
                     "AnimeNewsNetworkId", "ScannedAnimeNewsNetworkId" })
        {
            if (entry.Properties.TryGetValue(key, out var value) &&
                Convert.ToString(value, CultureInfo.InvariantCulture) is { Length: > 0 } text)
            {
                properties[key] = text;
            }
        }

        if (match is not null && (!entry.Properties.TryGetValue("ImdbId", out var confirmedId) ||
            string.IsNullOrWhiteSpace(Convert.ToString(confirmedId, CultureInfo.InvariantCulture))))
        {
            properties["ImdbId"] = match.ImdbId.ToString(CultureInfo.InvariantCulture);
        }
        var seriesId = match?.SeriesImdbId ?? (match is null && VideoIdentityCache.IsEpisode(entry.Name)
            ? VideoIdentityCache.FindNeighborSeries(store, entry, contentType, repository.GetAll())
            : null);
        if (seriesId is { } id)
        {
            properties["SeriesImdbId"] = id.ToString(CultureInfo.InvariantCulture);
        }

        var title = Path.GetFileNameWithoutExtension(entry.Name);
        var query = match?.Title ?? (string.IsNullOrWhiteSpace(title) ? entry.Name : title);
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        var catalogFile = entry.Type == CatalogDocumentType.File
            ? new OnlineMetadataFile(contentType, new CatalogMetadataSource(entry.Size))
            : null;
        var wikipediaTitle = ReadCatalogText("Title") ?? properties.GetValueOrDefault("Title") ?? query;
        foreach (var key in new[] { "Genre", "Type" })
        {
            if (ReadCatalogText(key) is { } value) properties[key] = value;
        }
        var sourceIds = sources.SourceIds;
        var tagged = sourceIds.Any(source =>
            source.Equals(TaggedMediaLookup.MusicSource, StringComparison.OrdinalIgnoreCase) ||
            source.Equals(TaggedMediaLookup.BookSource, StringComparison.OrdinalIgnoreCase))
            ? TaggedMediaLookup.Resolve(store, entry, fingerprint, contentType)
            : null;
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<OnlineMetadataResult>();

        foreach (var source in sourceIds)
        {
            var sourceId = source.ToLowerInvariant();
            if (sourceId == VideoIdentityCache.IdentitySourceId ||
                (sourceId is TaggedMediaLookup.MusicSource or TaggedMediaLookup.BookSource && tagged?.Source != sourceId))
            {
                continue;
            }

            properties.Remove("ContentType");
            var requestQuery = sourceId == "wikipedia" ? wikipediaTitle
                : tagged is { } lookup && lookup.Source == sourceId ? lookup.Query : query;
            var request = new OnlineMetadataRequest(requestQuery, null,
                language.Length == 2 && language != "iv" ? language : "en")
            {
                File = sourceId is TaggedMediaLookup.MusicSource or TaggedMediaLookup.BookSource ? null : catalogFile,
                Properties = new Dictionary<string, string>(properties, StringComparer.OrdinalIgnoreCase)
            };
            var run = await sources.FetchAsync([source], request, onlineMetadataTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (run.CollectedProperties is { } collected)
            {
                foreach (var key in facts.Keys.ToArray())
                {
                    if (collected.TryGetValue(key, out var value)) facts[key] = value;
                    else facts.Remove(key);
                }

                properties.Clear();
                foreach (var (key, value) in collected) properties[key] = value;
            }

            foreach (var (key, value) in run.Facts)
            {
                facts.TryAdd(key, value);
                if (run.CollectedProperties is null) properties.TryAdd(key, value);
            }
            results.AddRange(run.Results);
        }

        return new OnlineMetadataRun(facts, results);

        string? ReadCatalogText(string key) =>
            entry.Properties.TryGetValue(key, out var value) && value is string text && !string.IsNullOrWhiteSpace(text)
                ? text
                : null;
    }

    private sealed class CatalogMetadataSource(long length) : IMediaSource
    {
        public long Length => length;
        public long RemainingReadBytes => 0;

        public ValueTask<ReadOnlyMemory<byte>> ReadAsync(long offset, int count, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(ReadOnlyMemory<byte>.Empty);
        }
    }

    /// <summary>
    /// Stores the merged facts of one online metadata pass for the entry snapshot. Which sources answered and the
    /// URLs they fetched are kept in dedicated provenance fields, so the fetched URL never becomes a template fact.
    /// An empty pass replaces earlier facts instead of leaving a description to render stale values.
    /// </summary>
    internal void SaveOnlineMetadata(string entryId, string sourceFingerprint, OnlineMetadataRun run,
        DateTimeOffset capturedAtUtc, bool preserveMissingFacts = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFingerprint);
        ArgumentNullException.ThrowIfNull(run);

        var values = run.Facts
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value)
                && !IsOnlineMetadataProvenanceKey(pair.Key))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => TextValue(pair.Key, pair.Value))
            .ToList();
        var succeeded = run.Results.Where(result => result.Succeeded).ToArray();
        var sourceIds = succeeded.Select(result => result.SourceId).ToList();
        var urls = succeeded.Select(result => result.SourceUrl).OfType<string>().ToList();

        if (preserveMissingFacts)
        {
            var keys = values.Select(value => value.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var oldRecord in store.GetRecordsForEntry(entryId)
                         .Where(record => IsOnlineMetadataRecord(record) && record.Fingerprint == sourceFingerprint &&
                             record.State == MediaCacheRecordState.Captured)
                         .OrderByDescending(record => record.CapturedAtUtc))
            {
                foreach (var value in oldRecord.Metadata.Where(value => !string.IsNullOrWhiteSpace(value.Text)))
                {
                    switch (value.Key)
                    {
                        case OnlineMetadataSourcesKey:
                            sourceIds.AddRange(value.Text!.Split(", ", StringSplitOptions.RemoveEmptyEntries));
                            break;
                        case OnlineMetadataSourceUrlsKey:
                            urls.AddRange(value.Text!.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                            break;
                        default:
                            if (keys.Add(value.Key)) values.Add(value);
                            break;
                    }
                }
            }
        }

        AddProvenance(OnlineMetadataSourcesKey, sourceIds, ", ");
        AddProvenance(OnlineMetadataSourceUrlsKey, urls, " ");

        var record = new MediaCacheRecord
        {
            Id = MediaCacheRecord.CreateId(sourceFingerprint, MediaCacheRecord.HostPluginId, "1",
                OnlineMetadataCapability, OnlineMetadataSchemaId, 1),
            EntryId = entryId,
            Fingerprint = sourceFingerprint,
            PluginId = MediaCacheRecord.HostPluginId,
            PluginVersion = "1",
            Capability = OnlineMetadataCapability,
            SchemaId = OnlineMetadataSchemaId,
            SchemaVersion = 1,
            State = MediaCacheRecordState.Captured,
            CapturedAtUtc = capturedAtUtc,
            LastUsedAtUtc = capturedAtUtc,
            Metadata = values,
            SchemaFields = values.Select(value => new MediaMetadataFieldRecord { Key = value.Key, Type = value.Type })
                .ToList()
        };
        store.Save(new MediaCachePayload(record.WithRecalculatedSizes()));

        void AddProvenance(string key, List<string> entries, string separator)
        {
            if (entries.Count > 0)
            {
                values.Add(TextValue(key, string.Join(separator, entries.Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(value => value, StringComparer.Ordinal))));
            }
        }
    }
}

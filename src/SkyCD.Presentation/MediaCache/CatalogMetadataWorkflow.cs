using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Capabilities.Media;


namespace SkyCD.Presentation.MediaCache;

/// <summary>Looks up provider metadata and persists facts for the current catalog entry snapshot.</summary>
public sealed class CatalogMetadataWorkflow
{
    public static readonly TimeSpan DefaultOnlineMetadataTimeout = TimeSpan.FromSeconds(10);

    internal const string OnlineMetadataCapability = "online-metadata-facts";
    internal const string OnlineMetadataSchemaId = "skycd.online-metadata.facts";
    public const string OnlineMetadataSourcesKey = "OnlineMetadataSources";
    public const string OnlineMetadataSourceUrlsKey = "OnlineMetadataSourceUrls";

    private readonly CatalogDocumentRepository repository;
    private readonly IMediaCacheStore store;
    private readonly MediaExtensionManager sources;
    private readonly TimeSpan onlineMetadataTimeout;
    private readonly Func<AiScanPolicy>? optInPolicy;

    public CatalogMetadataWorkflow(CatalogDocumentRepository repository, IMediaCacheStore store,
        MediaExtensionManager sources, TimeSpan? onlineMetadataTimeout = null, Func<AiScanPolicy>? optInPolicy = null)
    {
        this.repository = repository;
        this.store = store;
        this.sources = sources;
        this.optInPolicy = optInPolicy;
        this.onlineMetadataTimeout = onlineMetadataTimeout ?? DefaultOnlineMetadataTimeout;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(this.onlineMetadataTimeout, TimeSpan.Zero);
    }

    public bool IsAvailable => sources.LookupSources(includeOptIn: true).Any();

    public bool CanRunOptInLookup => sources.CanRunOptInLookup();

    public async Task<bool> EnrichAsync(string entryId, CancellationToken cancellationToken, bool preserveMissingFacts = false,
        string? requestedField = null, bool includeOptIn = false, bool attachOriginalFile = false,
        IReadOnlyDictionary<string, string>? providerProperties = null, IReadOnlySet<string>? providerIds = null,
        IReadOnlyList<string>? missingFields = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsAvailable || repository.Get(entryId) is not { } entry)
        {
            return false;
        }

        var contentType = FileMimeTypeResolver.Resolve(entry);
        FileMimeTypeResolver.SaveResolvedType(repository, entry, contentType);
        var fingerprint = MediaSourceFingerprint.ForCatalogEntry(entry, repository.GetAll());
        var run = await GatherOnlineMetadataAsync(entry, fingerprint, requestedField, includeOptIn,
            attachOriginalFile, providerProperties, providerIds, missingFields, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (repository.Get(entryId) is not { } current ||
            MediaSourceFingerprint.ForCatalogEntry(current, repository.GetAll()) != fingerprint)
            return false;

        if (requestedField is not null && !run.Facts.ContainsKey(requestedField))
            return false;

        SaveOnlineMetadata(entryId, fingerprint, run.Facts, run.Results, DateTimeOffset.UtcNow,
            preserveMissingFacts || requestedField is not null);
        return true;
    }

    private async Task<(IReadOnlyDictionary<string, string> Facts, IReadOnlyList<MetadataGatheringResult> Results)> GatherOnlineMetadataAsync(CatalogDocument entry, string fingerprint,
        string? requestedField, bool includeOptIn, bool attachOriginalFile,
        IReadOnlyDictionary<string, string>? providerProperties, IReadOnlySet<string>? providerIds,
        IReadOnlyList<string>? missingFields, CancellationToken cancellationToken)
    {
        var contentType = FileMimeTypeResolver.Resolve(entry);
        if (requestedField is null && providerIds is null)
            await CaptureOptInMetadataAsync(entry, cancellationToken).ConfigureAwait(false);

        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var cachedPreviews = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var remainingBytes = 4 * 1024 * 1024;
        var currentRecords = store.GetRecordsForEntry(entry.Id).Where(record =>
                record.Fingerprint == fingerprint && record.State == MediaCacheRecordState.Captured)
            .OrderByDescending(record => record.Priority).ThenBy(record => record.Id, StringComparer.Ordinal).ToArray();
        var populatedFields = currentRecords.SelectMany(record => record.Metadata)
            .Where(field => field.GetPayload() is { } value && !string.IsNullOrWhiteSpace(value.ToString()))
            .Select(field => field.Key)
            .Concat(entry.Properties.Where(property => !string.IsNullOrWhiteSpace(property.Value?.ToString()))
                .Select(property => property.Key))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var record in currentRecords.Where(record => record.PluginId != MediaCacheRecord.HostPluginId ||
                     (requestedField is not null && IsOnlineMetadataRecord(record))))
        {
            foreach (var field in record.Metadata)
            {
                if (!IsOnlineMetadataProvenanceKey(field.Key) && field.GetPayload() is { } value &&
                    Convert.ToString(value, CultureInfo.InvariantCulture) is { Length: > 0 } text)
                {
                    properties.TryAdd(field.Key, text);
                }
            }
            if (!includeOptIn || attachOriginalFile || providerIds is not null)
                continue;
            foreach (var artifact in record.Artifacts)
            {
                if (artifact.Length <= 0 || artifact.Length > remainingBytes || cachedPreviews.ContainsKey(artifact.Key) ||
                    artifact.Key is not (KnownPropertyKeys.Thumbnail or KnownPropertyKeys.CoverImage) ||
                    !artifact.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (store.TryReadArtifact(record.Id, artifact.Key, out var data) && data.Length <= remainingBytes &&
                    Convert.ToHexString(SHA256.HashData(data)).Equals(artifact.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    cachedPreviews.Add(artifact.Key, data);
                    remainingBytes -= data.Length;
                }
            }
        }

        if (requestedField is not null)
            properties.Remove(requestedField);
        else if (includeOptIn && populatedFields.Contains(KnownPropertyKeys.Description))
        {
            var storedDescription = entry.Properties.FirstOrDefault(property =>
                property.Key.Equals(KnownPropertyKeys.Description, StringComparison.OrdinalIgnoreCase)).Value?.ToString();
            if (string.IsNullOrWhiteSpace(storedDescription))
                storedDescription = currentRecords.Select(record => ReadValue(record, KnownPropertyKeys.Description))
                    .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            if (!string.IsNullOrWhiteSpace(storedDescription))
                properties.TryAdd(KnownPropertyKeys.Description, storedDescription);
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

        if (providerProperties is not null)
        {
            foreach (var (key, value) in providerProperties)
                properties[key] = value;
        }

        var title = Path.GetFileNameWithoutExtension(entry.Name);
        var query = properties.GetValueOrDefault("Title") ?? (string.IsNullOrWhiteSpace(title) ? entry.Name : title);
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        using var catalogFile = entry.Type == CatalogDocumentType.File
            ? new MetadataGatheringInput(new CatalogMetadataSource(entry.Size)) { MimeType = contentType }
            : null;
        var wikipediaTitle = ReadCatalogText("Title") ?? properties.GetValueOrDefault("Title") ?? query;
        foreach (var key in new[] { "Genre", "Type" })
        {
            if (ReadCatalogText(key) is { } value) properties[key] = value;
        }
        var providers = sources.LookupSources(includeOptIn)
            .Where(source => (providerIds is null || providerIds.Contains(source.SourceId)) &&
                (requestedField is null || source.IsOptIn))
            .OrderBy(source => source.IsOptIn).ToArray();
        var sourceIds = providers.Select(source => source.SourceId).ToArray();
        var tagged = sourceIds.Any(source =>
            source.Equals(TaggedMediaLookup.MusicSource, StringComparison.OrdinalIgnoreCase) ||
            source.Equals(TaggedMediaLookup.BookSource, StringComparison.OrdinalIgnoreCase))
            ? TaggedMediaLookup.Resolve(store, entry, fingerprint, contentType)
            : null;
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<MetadataGatheringResult>();

        var allowOptIn = optInPolicy?.Invoke().ShouldScan(entry.Size, contentType) ?? true;
        foreach (var provider in providers)
        {
            string[] requestedKeys = requestedField is not null ? [requestedField] : (missingFields ?? [])
                .Where(key => !properties.ContainsKey(key) && !populatedFields.Contains(key)).ToArray();
            if (provider.IsOptIn && providerIds is null && (!allowOptIn || requestedKeys.Length == 0))
                continue;

            var source = provider.SourceId;
            var sourceId = source.ToLowerInvariant();
            if (providerIds is null && (sourceId is TaggedMediaLookup.MusicSource or TaggedMediaLookup.BookSource) &&
                tagged?.Source != sourceId)
            {
                continue;
            }

            properties.Remove(KnownPropertyKeys.MimeType);
            var requestQuery = providerIds is not null ? string.Empty : sourceId == "wikipedia" ? wikipediaTitle
                : tagged is { } lookup && lookup.Source == sourceId ? lookup.Query : query;
            var file = sourceId is TaggedMediaLookup.MusicSource or TaggedMediaLookup.BookSource ? null : catalogFile;
            var mayReadAudio = contentType?.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) == true;
            using var original = provider.IsOptIn && (attachOriginalFile || mayReadAudio)
                ? OpenOriginalInput(entry, contentType)
                : null;
            if (provider.IsOptIn && attachOriginalFile && original is null)
                continue;

            var run = await sources.FetchAsync([source], MetadataTarget.Text(requestQuery),
                language.Length == 2 && language != "iv" ? language : "en", properties,
                provider.IsOptIn ? Timeout.InfiniteTimeSpan : onlineMetadataTimeout, cancellationToken, original ?? file,
                provider.IsOptIn ? cachedPreviews : null, throwOnFailure: requestedField is not null)
                .ConfigureAwait(false);
            if (original?.Path is { } path && !MatchesOriginal(entry, new FileInfo(path)))
                continue;

            foreach (var key in facts.Keys.ToArray())
            {
                if (run.CollectedProperties.TryGetValue(key, out var value)) facts[key] = value;
                else facts.Remove(key);
            }

            properties.Clear();
            foreach (var (key, value) in run.CollectedProperties) properties[key] = value;
            foreach (var (key, value) in run.Facts)
            {
                if (requestedField is not null
                    ? key.Equals(requestedField, StringComparison.OrdinalIgnoreCase)
                    : !provider.IsOptIn || providerIds is not null || requestedKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
                    facts.TryAdd(key, value);
            }
            results.AddRange(run.Results);
        }

        return (facts, results);

        string? ReadCatalogText(string key) =>
            entry.Properties.TryGetValue(key, out var value) && value is string text && !string.IsNullOrWhiteSpace(text)
                ? text
                : null;
    }

    private MetadataGatheringInput? OpenOriginalInput(CatalogDocument entry, string? contentType)
    {
        if (entry.Type != CatalogDocumentType.File ||
            !entry.Properties.TryGetValue(KnownPropertyKeys.FullName, out var value) ||
            value is not string path || !Path.IsPathFullyQualified(path))
            return null;

        var catalog = repository.GetAll().ToDictionary(document => document.Id, StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal) { entry.Id };
        for (var parentId = entry.ParentId; parentId is not null && visited.Add(parentId) &&
            catalog.TryGetValue(parentId, out var parent); parentId = parent.ParentId)
        {
            if (parent.Type == CatalogDocumentType.NetworkFolder)
                return null;
        }

        return MatchesOriginal(entry, new FileInfo(path))
            ? new MetadataGatheringInput(path) { MimeType = contentType }
            : null;
    }

    private static bool MatchesOriginal(CatalogDocument entry, FileInfo file) =>
        file.Exists && file.Length == entry.Size && MediaMetadataService.MatchesRecordedTimestamp(entry, file);

    public string? ReadField(string entryId, string key)
    {
        if (repository.Get(entryId) is not { } entry)
            return null;
        var fingerprint = MediaSourceFingerprint.ForCatalogEntry(entry, repository.GetAll());
        return store.GetRecordsForEntry(entryId)
            .Where(record => record.State == MediaCacheRecordState.Captured && record.Fingerprint == fingerprint)
            .OrderByDescending(record => record.Priority).ThenByDescending(record => record.CapturedAtUtc)
            .Select(record => ReadValue(record, key))
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
    }

    public void ClearField(string entryId, string key)
    {
        foreach (var storedRecord in store.GetRecordsForEntry(entryId).Where(IsOnlineMetadataRecord))
        {
            if (!storedRecord.Metadata.Any(field => field.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
                continue;
            var record = storedRecord.Clone();
            record.Metadata = record.Metadata.Where(field => !field.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList();
            record.SchemaFields = record.SchemaFields.Where(field => !field.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList();
            store.Save(new MediaCachePayload(record.WithRecalculatedSizes()));
        }
    }

    public static bool IsOnlineMetadataRecord(MediaCacheRecord record) =>
        record.PluginId == MediaCacheRecord.HostPluginId && record.Capability == OnlineMetadataCapability;

    private static bool IsOnlineMetadataProvenanceKey(string key) =>
        key.Equals(OnlineMetadataSourcesKey, StringComparison.Ordinal) ||
        key.Equals(OnlineMetadataSourceUrlsKey, StringComparison.Ordinal);

    internal static string? ReadValue(MediaCacheRecord record, string key) =>
        record.Metadata.FirstOrDefault(value => value.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Text;

    public bool CanClearField(string entryId, string key) =>
        store.GetRecordsForEntry(entryId).Any(record => IsOnlineMetadataRecord(record) &&
            !string.IsNullOrWhiteSpace(ReadValue(record, key)));

    private static MediaMetadataValueRecord TextValue(string key, string value) =>
        new() { Key = key, Type = CachedMetadataType.Text, Text = value };

    private async Task CaptureOptInMetadataAsync(CatalogDocument entry, CancellationToken cancellationToken)
    {
        if (entry.Type != CatalogDocumentType.File ||
            !entry.Properties.TryGetValue(KnownPropertyKeys.FullName, out var value) ||
            value is not string path || !Path.IsPathFullyQualified(path) || !File.Exists(path))
        {
            return;
        }

        var file = new FileInfo(path);
        if (!file.Exists || file.Length != entry.Size || !MediaMetadataService.MatchesRecordedTimestamp(entry, file))
            return;

        var request = MediaExtractionRequest.ForCatalogEntry(entry,
            token => MediaMetadataService.OpenReadAsync(path, token), repository.GetAll(),
            providerSelection: MediaProviderSelection.OptInMetadata);
        if (sources.ResolveProviders(request.Item, request.ProviderSelection, request.SourcePath).Count == 0)
            return;

        var scheduler = new MediaExtractionScheduler(sources, store);
        await scheduler.ProcessAsync(request, cancellationToken: cancellationToken,
            limits: sources.GetWholeFileReadLimits(file.Length)).ConfigureAwait(false);
    }

    private sealed class CatalogMetadataSource(long length) : MemoryStream([], writable: false)
    {
        public override long Length => length;
    }

    /// <summary>
    /// Stores the merged facts of one online metadata pass for the entry snapshot. Which sources answered and the
    /// URLs they fetched are kept in dedicated provenance fields, so the fetched URL never becomes a template fact.
    /// An empty pass replaces earlier facts instead of leaving a description to render stale values.
    /// </summary>
    internal void SaveOnlineMetadata(string entryId, string sourceFingerprint, IReadOnlyDictionary<string, string> facts,
        IReadOnlyList<MetadataGatheringResult> results,
        DateTimeOffset capturedAtUtc, bool preserveMissingFacts = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFingerprint);

        var values = facts
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value)
                && !IsOnlineMetadataProvenanceKey(pair.Key))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => TextValue(pair.Key, pair.Value))
            .ToList();
        var sourceIds = results.Select(result => result.SourceId).ToList();
        var urls = results.Select(result => result.SourceUrl).Where(url => !string.IsNullOrWhiteSpace(url))
            .OfType<string>().ToList();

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

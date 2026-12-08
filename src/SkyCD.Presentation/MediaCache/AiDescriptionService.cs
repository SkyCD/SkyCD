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
using SkyCD.Presentation.MediaCache.Exceptions;

namespace SkyCD.Presentation.MediaCache;

/// <summary>
/// Host-side AI description surface over the durable media cache. Reading and clearing never require a
/// provider, so stored descriptions stay available offline and while the plugin is disabled. Generation
/// runs on request or after a user-initiated catalog add with an enabled provider.
/// </summary>
public sealed class AiDescriptionService
{
    /// <summary>Bounded parallelism for a batch generation pass.</summary>
    public const int MaxBatchConcurrency = 2;

    /// <summary>Per-source bound for the online metadata lookups a generation pass makes.</summary>
    public static readonly TimeSpan DefaultOnlineMetadataTimeout = TimeSpan.FromSeconds(10);

    private const string ContextFingerprintKey = "AiDescriptionContextFingerprint";

    private readonly CatalogDocumentRepository repository;
    private readonly IMediaCacheStore store;
    private readonly IDescriptionGeneratorCapability? capability;
    private readonly Func<AiScanPolicy>? scanPolicyFactory;
    private readonly IOnlineMetadataService? onlineMetadata;
    private readonly TimeSpan onlineMetadataTimeout;

    public AiDescriptionService(
        CatalogDocumentRepository repository,
        IMediaCacheStore store,
        IDescriptionGeneratorCapability? capability = null,
        Func<AiScanPolicy>? scanPolicyFactory = null,
        IOnlineMetadataService? onlineMetadata = null,
        TimeSpan? onlineMetadataTimeout = null)
    {
        this.repository = repository ?? throw new ArgumentNullException(nameof(repository));
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.capability = capability;
        this.scanPolicyFactory = scanPolicyFactory;
        this.onlineMetadata = onlineMetadata;
        this.onlineMetadataTimeout = onlineMetadataTimeout ?? DefaultOnlineMetadataTimeout;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(this.onlineMetadataTimeout, TimeSpan.Zero);
    }

    /// <summary>Reports the configured provider and the context an explicit pass would use.</summary>
    public AiDescriptionProviderInfo GetProviderInfo()
    {
        if (capability is null)
        {
            return new AiDescriptionProviderInfo(false, false, string.Empty, string.Empty, null, "unknown", null,
                "no AI description plugin is available");
        }

        if (capability is IDescriptionGenerationPlanner planner)
        {
            var plan = planner.GetPlan();
            return new AiDescriptionProviderInfo(true, plan.IsEnabled, plan.ProviderName, plan.ProviderVersion,
                plan.Model, plan.ProcessingDestination, plan.ContextOptions, plan.UnavailableReason);
        }

        return new AiDescriptionProviderInfo(true, true, capability.GetType().Name, string.Empty, null, "unknown",
            null, null);
    }

    /// <summary>
    /// Reads the stored description for an entry without starting generation or contacting a provider.
    /// Missing, stale and failed states are reported explicitly so the UI can show what is known offline.
    /// </summary>
    public AiDescriptionDetails Read(string entryId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        var entry = repository.Get(entryId);
        if (entry is null)
        {
            return AiDescriptionDetails.Unavailable(entryId);
        }

        var records = store.GetRecordsForEntry(entryId)
            .Where(CatalogDescriptionService.IsGeneratedDescriptionRecord)
            .ToArray();
        if (records.Length == 0)
        {
            return AiDescriptionDetails.Unavailable(entryId);
        }

        var currentFingerprint = MediaSourceFingerprint.ForCatalogEntry(entry, repository.GetAll());
        var accepted = records
            .Where(record => !string.IsNullOrWhiteSpace(CatalogDescriptionService.ReadDescriptionText(record)))
            .Where(record => record.State is MediaCacheRecordState.Captured
                or MediaCacheRecordState.Stale or MediaCacheRecordState.Missing)
            .OrderBy(record => record.State == MediaCacheRecordState.Captured ? 0 : 1)
            .ThenByDescending(record => record.CapturedAtUtc)
            .FirstOrDefault();

        if (accepted is not null)
        {
            var stale = accepted.State != MediaCacheRecordState.Captured ||
                        !string.Equals(accepted.Fingerprint, currentFingerprint, StringComparison.Ordinal);
            return Details(entryId, accepted, stale ? AiDescriptionState.Stale : AiDescriptionState.Current);
        }

        var failed = records
            .Where(record => record.State == MediaCacheRecordState.Failed)
            .OrderByDescending(record => record.CapturedAtUtc)
            .FirstOrDefault();
        return failed is null
            ? AiDescriptionDetails.Unavailable(entryId)
            : Details(entryId, failed, AiDescriptionState.Failed);
    }

    /// <summary>
    /// Runs one explicit generation request. Unless <paramref name="regenerate"/> is true, an entry whose
    /// source and context fingerprints still match its stored description is skipped without provider traffic.
    /// </summary>
    public async Task<AiDescriptionGenerationOutcome> GenerateAsync(
        string entryId,
        bool regenerate,
        CancellationToken cancellationToken,
        bool attachOriginalFile = false,
        bool fillMissingData = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        cancellationToken.ThrowIfCancellationRequested();
        var provider = GetProviderInfo();
        if (!provider.IsPluginAvailable)
        {
            throw new AiDescriptionUnavailableException("no AI description plugin is available");
        }
        if (!provider.IsEnabled)
        {
            throw new AiDescriptionUnavailableException(provider.UnavailableReason ?? "generation is disabled");
        }

        var entry = repository.Get(entryId);
        if (entry is not null)
        {
            var contentType = FileMimeTypeResolver.Resolve(entry);
            FileMimeTypeResolver.SaveResolvedType(repository, entry, contentType);
            if (!(scanPolicyFactory?.Invoke() ?? AiScanPolicy.Unrestricted).ShouldScan(entry.Size, contentType))
            {
                return new AiDescriptionGenerationOutcome(Read(entryId), Skipped: true);
            }
        }

        var descriptions = new CatalogDescriptionService(repository, store);
        var options = provider.ContextOptions ?? new DescriptionContextOptions();
        var context = attachOriginalFile ? descriptions.BuildOriginal(entryId, options) : descriptions.Build(entryId, options);
        if (!regenerate && IsUnchanged(entryId, context))
        {
            return new AiDescriptionGenerationOutcome(Read(entryId), Skipped: true);
        }

        if (entry is not null && onlineMetadata is { SourceIds.Count: > 0 } sources)
        {
            var run = await GatherOnlineMetadataAsync(entry, context.SourceFingerprint, sources, cancellationToken)
                .ConfigureAwait(false);
            descriptions.SaveOnlineMetadata(entryId, context.SourceFingerprint, run, DateTimeOffset.UtcNow,
                preserveMissingFacts: fillMissingData);
            context = attachOriginalFile ? descriptions.BuildOriginal(entryId, options) : descriptions.Build(entryId, options);
        }

        if (fillMissingData && (Read(entryId).HasText ||
            (entry?.Properties.TryGetValue("Description", out var existing) == true &&
                !string.IsNullOrWhiteSpace(existing?.ToString()))))
        {
            return new AiDescriptionGenerationOutcome(Read(entryId), Skipped: true);
        }

        var description = await capability!
            .GenerateAsync(context, cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        descriptions.Save(context, description);
        return new AiDescriptionGenerationOutcome(Read(entryId), Skipped: false);
    }

    private async Task<OnlineMetadataRun> GatherOnlineMetadataAsync(CatalogDocument entry, string fingerprint,
        IOnlineMetadataService sources, CancellationToken cancellationToken)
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
    /// Runs a batch with bounded concurrency. Every entry settles with its own result;
    /// cancellation stops new work and marks unfinished entries as cancelled instead of failing the pass.
    /// </summary>
    public async Task<AiDescriptionBatchResult> GenerateBatchAsync(
        IReadOnlyList<string> entryIds,
        bool regenerate,
        IProgress<AiDescriptionBatchProgress>? progress,
        CancellationToken cancellationToken,
        bool attachOriginalFiles = false,
        bool fillMissingData = false)
    {
        ArgumentNullException.ThrowIfNull(entryIds);
        var ids = entryIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
        var results = new AiDescriptionBatchItemResult[ids.Length];
        if (ids.Length == 0)
        {
            return new AiDescriptionBatchResult(results);
        }

        var provider = GetProviderInfo();
        if (!provider.IsPluginAvailable || !provider.IsEnabled)
        {
            throw new AiDescriptionUnavailableException(provider.UnavailableReason ??
                "no AI description plugin is available");
        }

        using var gate = new SemaphoreSlim(MaxBatchConcurrency, MaxBatchConcurrency);
        var completed = 0;
        await Task.WhenAll(ids.Select(async (entryId, index) =>
        {
            var acquired = false;
            try
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                acquired = true;
                var outcome = await GenerateAsync(entryId, regenerate, cancellationToken, attachOriginalFiles, fillMissingData)
                    .ConfigureAwait(false);
                results[index] = new AiDescriptionBatchItemResult(entryId, ResolveName(entryId),
                    outcome.Skipped ? AiDescriptionBatchItemOutcome.Skipped : AiDescriptionBatchItemOutcome.Generated);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                results[index] = new AiDescriptionBatchItemResult(entryId, ResolveName(entryId),
                    AiDescriptionBatchItemOutcome.Cancelled);
            }
            catch (Exception exception)
            {
                results[index] = new AiDescriptionBatchItemResult(entryId, ResolveName(entryId),
                    AiDescriptionBatchItemOutcome.Failed, exception.Message);
            }
            finally
            {
                if (acquired)
                {
                    gate.Release();
                }

                var finished = Interlocked.Increment(ref completed);
                progress?.Report(new AiDescriptionBatchProgress(finished, ids.Length, results[index]));
            }
        })).ConfigureAwait(false);

        return new AiDescriptionBatchResult(results);
    }

    /// <summary>Drops every stored description of the entry while leaving the catalog and comments untouched.</summary>
    public int Clear(string entryId) => new CatalogDescriptionService(repository, store).Clear(entryId);

    private bool IsUnchanged(string entryId, DescriptionContext context) =>
        store.GetRecordsForEntry(entryId)
            .Where(CatalogDescriptionService.IsGeneratedDescriptionRecord)
            .Any(record =>
                record.State == MediaCacheRecordState.Captured &&
                string.Equals(record.Fingerprint, context.SourceFingerprint, StringComparison.Ordinal) &&
                string.Equals(CatalogDescriptionService.ReadValue(record, ContextFingerprintKey),
                    context.ContextFingerprint, StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(CatalogDescriptionService.ReadDescriptionText(record)));

    private string ResolveName(string entryId) => repository.Get(entryId)?.Name ?? entryId;

    private static AiDescriptionDetails Details(string entryId, MediaCacheRecord record, AiDescriptionState state) =>
        new(entryId,
            state,
            CatalogDescriptionService.ReadDescriptionText(record),
            CatalogDescriptionService.ReadValue(record, "AiDescriptionAgent"),
            CatalogDescriptionService.ReadValue(record, "AiDescriptionModel"),
            record.PluginVersion,
            CatalogDescriptionService.ReadValue(record, "AiDescriptionPromptVersion"),
            CatalogDescriptionService.ReadValue(record, "AiDescriptionLanguage"),
            CatalogDescriptionService.ReadValue(record, "AiDescriptionOrigin"),
            CatalogDescriptionService.ReadValue(record, "AiDescriptionProcessingDestination"),
            record.CapturedAtUtc,
            record.FailureReason);
}

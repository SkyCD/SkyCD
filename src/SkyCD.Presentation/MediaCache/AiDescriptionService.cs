using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents.Repository;
using SkyCD.Documents.Enum;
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

        if (onlineMetadata is { SourceIds.Count: > 0 } sources)
        {
            context = await CaptureOnlineMetadataAsync(descriptions, entryId, context, sources, attachOriginalFile,
                options, cancellationToken, fillMissingData).ConfigureAwait(false);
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

    /// <summary>
    /// Queries applicable enabled sources and stores the merged facts before generation, so the
    /// generator sees them as context parts and description templates can render them from the cache afterwards.
    /// </summary>
    private async Task<DescriptionContext> CaptureOnlineMetadataAsync(CatalogDescriptionService descriptions,
        string entryId, DescriptionContext context, IOnlineMetadataService sources, bool attachOriginalFile,
        DescriptionContextOptions options, CancellationToken cancellationToken, bool fillMissingData)
    {
        var entry = repository.Get(entryId);
        if (entry is null)
        {
            return context;
        }

        var title = Path.GetFileNameWithoutExtension(entry.Name);
        var contentType = FileMimeTypeResolver.Resolve(entry);
        FileMimeTypeResolver.SaveResolvedType(repository, entry, contentType);
        var isVideo = entry.Type == CatalogDocumentType.File &&
            contentType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true;
        var taggedLookup = sources.SourceIds.Any(source =>
            source.Equals(TaggedMediaLookup.MusicSource, StringComparison.OrdinalIgnoreCase) ||
            source.Equals(TaggedMediaLookup.BookSource, StringComparison.OrdinalIgnoreCase))
            ? TaggedMediaLookup.Resolve(store, entry, context.SourceFingerprint, contentType)
            : null;
        var hasEpisodeNumber = VideoIdentityCache.IsEpisode(entry.Name);
        var match = entry.Type == CatalogDocumentType.File
            ? await VideoIdentityCache.ResolveAsync(store, entry, context.SourceFingerprint, contentType, sources,
                onlineMetadataTimeout, cancellationToken)
                .ConfigureAwait(false)
            : null;
        var imdbId = match?.ImdbId ?? (isVideo ? ReadPositiveId("ImdbId") : null) ?? (isVideo && hasEpisodeNumber
            ? VideoIdentityCache.FindNeighborSeries(store, entry, repository.GetAll())
            : null);
        var language = ResolveLookupLanguage();
        var query = match?.Title ?? (string.IsNullOrWhiteSpace(title) ? entry.Name : title);
        var generalSources = new List<string>();
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<OnlineMetadataResult>();
        foreach (var source in sources.SourceIds)
        {
            switch (source.ToLowerInvariant())
            {
                case "anidb" when isVideo && ReadPositiveId("AniDbId") is { } aid:
                    await FetchDirectAsync(source, $"https://anidb.net/anime/{aid}").ConfigureAwait(false);
                    break;
                case "ann" when isVideo && ReadPositiveId("AnimeNewsNetworkId") is { } annId:
                    await FetchDirectAsync(source, $"https://www.animenewsnetwork.com/encyclopedia/anime.php?id={annId}")
                        .ConfigureAwait(false);
                    break;
                case "imdb" when imdbId is not null:
                    await FetchDirectAsync(source,
                        $"https://www.imdb.com/title/tt{imdbId.Value.ToString("D7", CultureInfo.InvariantCulture)}/")
                        .ConfigureAwait(false);
                    break;
                case "wikipedia" when isVideo && !hasEpisodeNumber && match?.SeriesImdbId is null:
                    generalSources.Add(source);
                    break;
                case TaggedMediaLookup.MusicSource or TaggedMediaLookup.BookSource:
                    if (taggedLookup is { } lookup && source.Equals(lookup.Source, StringComparison.OrdinalIgnoreCase))
                        await FetchSourceAsync(source, new OnlineMetadataRequest(lookup.Query, null, language))
                            .ConfigureAwait(false);
                    break;
                case VideoIdentityCache.IdentitySourceId or "anidb" or "ann" or "imdb" or "wikipedia" or "tvcom":
                    break;
                default:
                    generalSources.Add(source);
                    break;
            }
        }

        await FlushGeneralSourcesAsync().ConfigureAwait(false);
        var run = new OnlineMetadataRun(facts, results);
        descriptions.SaveOnlineMetadata(entryId, context.SourceFingerprint, run, DateTimeOffset.UtcNow, preserveMissingFacts: fillMissingData);
        return attachOriginalFile
            ? descriptions.BuildOriginal(entryId, options)
            : descriptions.Build(entryId, options);

        int? ReadPositiveId(string key) => ReadId(key) ?? ReadId("Scanned" + key);

        int? ReadId(string key) => entry.Properties.TryGetValue(key, out var value) &&
            int.TryParse(value?.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
                ? id : null;

        Task FetchDirectAsync(string source, string url) =>
            FetchSourceAsync(source, new OnlineMetadataRequest(null, url, language));

        async Task FetchSourceAsync(string source, OnlineMetadataRequest request)
        {
            await FlushGeneralSourcesAsync().ConfigureAwait(false);
            Merge(await sources.FetchAsync([source], request,
                onlineMetadataTimeout, cancellationToken).ConfigureAwait(false));
        }

        async Task FlushGeneralSourcesAsync()
        {
            if (generalSources.Count == 0) return;
            Merge(await sources.FetchAsync(generalSources.ToArray(), new OnlineMetadataRequest(query, null, language),
                onlineMetadataTimeout, cancellationToken).ConfigureAwait(false));
            generalSources.Clear();
        }

        void Merge(OnlineMetadataRun metadata)
        {
            foreach (var (key, value) in metadata.Facts) facts.TryAdd(key, value);
            results.AddRange(metadata.Results);
        }
    }

    private static string ResolveLookupLanguage()
    {
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return language.Length == 2 && !string.Equals(language, "iv", StringComparison.Ordinal) ? language : "en";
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

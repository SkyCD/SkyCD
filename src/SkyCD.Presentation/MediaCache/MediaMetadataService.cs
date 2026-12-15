using SkyCD.Presentation.Localization;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Indexing;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Host.Indexing;
using SkyCD.Plugin.Host.Media;
using SkyCD.Presentation.Operations;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MediaCache;

public sealed class MediaMetadataService
{

    private const int FileBufferBytes = 128 * 1024;
    private readonly MediaExtensionManager manager;
    private readonly MediaExtractionScheduler scheduler;
    private readonly IndexWorkItemSequence? workItems;
    private readonly TimeProvider timeProvider;
    private readonly IReadOnlyList<ICatalogFileSource> fileSources;
    private readonly IReadOnlySet<string>? secretNames;

    public MediaMetadataService(MediaExtensionManager manager, IMediaCacheStore store, TimeProvider? timeProvider = null,
        IndexWorkItemSequence? workItems = null, IReadOnlyList<ICatalogFileSource>? fileSources = null,
        IReadOnlySet<string>? secretNames = null)
    {
        this.manager = manager ?? throw new ArgumentNullException(nameof(manager));
        scheduler = new MediaExtractionScheduler(manager, store, timeProvider);
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.workItems = workItems;
        this.fileSources = fileSources ?? [];
        this.secretNames = secretNames;
    }

    /// <summary>
    /// True when a scan can collect metadata, previews, or contributed entries.
    /// </summary>
    public bool CanCollect => manager.HasMetadataProviders ||
                              workItems is { HasWorkItemProviders: true };

    internal static void SaveCatalogProperties(
        CatalogDocumentRepository repository, string entryId, PropertiesCollection updates)
    {
        if (updates.Count == 0) return;

        DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            if (repository.Get(entryId) is { } current)
            {
                ApplyCatalogProperties(current.Properties, updates);
                repository.Save(entryId, current);
            }
        });
    }

    internal static void ApplyCatalogProperties(PropertiesCollection properties, PropertiesCollection updates)
    {
        foreach (var (key, value) in updates)
        {
            properties[key] = value;
        }
    }

    public async Task<MediaMetadataOutcome> CollectAsync(
        CatalogDocument entry,
        IReadOnlyList<CatalogDocument> catalog,
        IProgress<MediaProgress>? progress = null,
        CancellationToken cancellationToken = default,
        string? batchId = null,
        IProgress<MediaThumbnail>? thumbnailProgress = null,
        IOperationProgress? operationProgress = null,
        PropertiesCollection? catalogProperties = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(catalog);

        var path = ReadString(entry.Properties, KnownPropertyKeys.FullName);
        var inspection = string.IsNullOrWhiteSpace(path) ? ResolveInspection(entry) : null;
        using var download = inspection is { } source
            ? await TryDownloadForInspectionAsync(source.Record, source.MimeType, operationProgress, cancellationToken)
                .ConfigureAwait(false)
            : null;
        if (download is not null)
        {
            path = download.Path;
            ReportDownloadProgress(TextKeys.ReadingMediaMetadata);
        }

        void ReportDownloadProgress(string key) =>
            operationProgress?.ReportInfo(LocalizationService.Current.Get(key), entry.Name);

        if (string.IsNullOrWhiteSpace(path))
        {
            return MediaMetadataOutcome.Skipped(entry.Id, MediaMetadataSkipReason.NoSourcePath);
        }

        FileInfo file;
        try
        {
            file = new FileInfo(path);
            if (!file.Exists)
            {
                return MediaMetadataOutcome.Skipped(entry.Id, MediaMetadataSkipReason.SourceUnavailable);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or NotSupportedException)
        {
            return MediaMetadataOutcome.Skipped(entry.Id, MediaMetadataSkipReason.SourceUnavailable);
        }

        if (download is not null)
        {
            entry.Properties[KnownPropertyKeys.MimeType] = download.ContentType;
        }
        else if (file.Length != entry.Size || !MatchesRecordedTimestamp(entry, file))
        {
            return MediaMetadataOutcome.Skipped(entry.Id, MediaMetadataSkipReason.SourceChanged);
        }

        var stored = false;
        MediaMetadataOutcome? failure = null;
        var pending = thumbnailProgress is null ? null : new FirstThumbnailForwarder(thumbnailProgress);
        var name = entry.Name ?? Path.GetFileName(path);
        foreach (var selection in new[] { MediaProviderSelection.Standard, MediaProviderSelection.OptInMetadata })
        {
            var destination = catalogProperties is { Count: 0 } ? catalogProperties : null;
            var request = MediaExtractionRequest.ForCatalogEntry(
                entry, token => OpenReadAsync(path, token), catalog, batchId: batchId, providerSelection: selection,
                temporarySourcePath: download?.Path, sourceSize: download is null ? null : file.Length,
                properties: destination);
            if (manager.ResolveProviders(request.Item, selection, request.SourcePath).Count == 0)
            {
                continue;
            }

            var limits = selection == MediaProviderSelection.OptInMetadata
                ? new MediaExecutionLimits(SourceBytes: Math.Max(file.Length, 1), Concurrency: 1,
                    TimeoutMilliseconds: int.MaxValue)
                : download is not null ? manager.GetWholeFileReadLimits(file.Length) : null;
            var selectionThumbnails = pending is null
                ? null
                : new Progress<MediaThumbnail>(thumbnail => pending.Offer(name, thumbnail));
            var outcome = await scheduler.ProcessAsync(request, progress, cancellationToken, limits, selectionThumbnails)
                .ConfigureAwait(false);
            if (outcome.SourceUnavailable)
            {
                destination?.Clear();
                failure ??= MediaMetadataOutcome.Skipped(entry.Id, MediaMetadataSkipReason.SourceUnavailable);
                continue;
            }

            ApplyDetectedMimeType(entry, outcome.Records);
            if (destination is not null)
            {
                RetainCatalogProperties(destination, outcome);
            }

            var failed = outcome.Records.FirstOrDefault(record => record.State == MediaCacheRecordState.Failed);
            if (failed is not null)
            {
                failure ??= new MediaMetadataOutcome(entry.Id, Stored: false, MediaMetadataSkipReason.Failed, failed.FailureReason);
                continue;
            }

            stored = true;
        }

        var workItemOutcome = await IndexWorkItemMetadataAsync(entry, path, file, catalog, batchId, cancellationToken)
            .ConfigureAwait(false);
        stored |= workItemOutcome.Stored;
        if (workItemOutcome.Failures.Count > 0)
        {
            var workItemFailure = string.Join(Environment.NewLine, workItemOutcome.Failures);
            failure = failure is null
                ? new MediaMetadataOutcome(entry.Id, Stored: false, MediaMetadataSkipReason.Failed, workItemFailure)
                : failure with
                {
                    FailureReason = string.Join(Environment.NewLine,
                    new[] { failure.FailureReason, workItemFailure }.Where(reason => !string.IsNullOrWhiteSpace(reason)))
                };
        }

        var outcomeWithMetadata = failure is not null
            ? failure with { Stored = stored }
            : (stored
            ? new MediaMetadataOutcome(entry.Id, Stored: true, MediaMetadataSkipReason.None, FailureReason: null)
            : MediaMetadataOutcome.Skipped(entry.Id, MediaMetadataSkipReason.NoProvider));
        return outcomeWithMetadata with
        {
            Members = workItemOutcome.Items.Select(item => new IndexedCatalogMember(item.Name, item.SizeBytes, item.ModifiedUtc,
                CatalogPropertiesForExcerpt(item.Properties?.GetValueOrDefault(KnownPropertyKeys.TextExcerpt) as string))).ToArray()
        };
    }

    internal bool CanTryRemoteInspection(CatalogDocument entry) =>
        string.IsNullOrWhiteSpace(ReadString(entry.Properties, KnownPropertyKeys.FullName)) &&
        GetInspectionMimeType(entry) is not null;

    private (CatalogRecord Record, string MimeType)? ResolveInspection(CatalogDocument entry)
    {
        if (GetInspectionMimeType(entry) is not { } expected)
        {
            return null;
        }

        var record = CatalogRecordProjection.Read(entry, secretNames: secretNames);
        if (!Equals(record.Properties.GetValueOrDefault(KnownPropertyKeys.MimeType), expected))
        {
            var properties = new Dictionary<string, object?>(record.Properties, StringComparer.Ordinal)
            {
                [KnownPropertyKeys.MimeType] = expected
            };
            record = record with { Properties = new ReadOnlyDictionary<string, object?>(properties) };
        }

        return (record, expected);
    }

    private string? GetInspectionMimeType(CatalogDocument entry)
    {
        if (fileSources.Count == 0 || entry.Type != CatalogDocumentType.File ||
            FileMimeTypeResolver.Resolve(entry) is not { } expected || MediaMimeType.IsGeneric(expected) ||
            WellKnownAiScanExclusions.ExecutableMimeTypes.Contains(expected, StringComparer.OrdinalIgnoreCase) ||
            WellKnownAiScanExclusions.ExecutableMimeTypes.Contains(
                FileMimeTypeResolver.FromExtension(Path.GetExtension(entry.Name)), StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        return expected;
    }

    private async Task<TemporaryMetadataSource?> TryDownloadForInspectionAsync(CatalogRecord record, string mimeType,
        IOperationProgress? progress, CancellationToken cancellationToken)
    {
        try
        {
            return await TemporaryMetadataSource.DownloadAsync(record.Name, mimeType,
                token => OpenInspectionStreamAsync(record, token),
                () => progress?.ReportInfo(LocalizationService.Current.Get(AppUiKeys.DownloadingForInspection), record.Name),
                cancellationToken).ConfigureAwait(false);
        }
        catch (CatalogFileSourceNotSupportedException)
        {
            return null;
        }
    }

    private async Task<Stream> OpenInspectionStreamAsync(CatalogRecord record, CancellationToken cancellationToken)
    {
        foreach (var source in fileSources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await source.OpenCatalogItemAsStreamAsync(record, cancellationToken).ConfigureAwait(false);
            }
            catch (CatalogFileSourceNotSupportedException)
            {
                // Give the remaining providers a chance to open the record.
            }
        }

        throw new CatalogFileSourceNotSupportedException(record.Name);
    }

    /// <summary>
    /// Runs plugin-contributed work items for the source and stores their metadata on the owning entry.
    /// Item results use an item-scoped fingerprint so several contained files keep separate records.
    /// </summary>
    private async Task<WorkItemMetadataOutcome> IndexWorkItemMetadataAsync(
        CatalogDocument entry,
        string path,
        FileInfo file,
        IReadOnlyList<CatalogDocument> catalog,
        string? batchId,
        CancellationToken cancellationToken)
    {
        if (workItems is not { HasWorkItemProviders: true } sequence)
        {
            return WorkItemMetadataOutcome.Empty;
        }

        var indexed = await sequence.ProcessAsync(new IndexWorkItemRequest
        {
            FileName = Path.GetFileName(path),
            SizeBytes = file.Length,
            SourcePath = path,
            OpenSource = token => OpenReadAsync(path, token)
        }, cancellationToken).ConfigureAwait(false);

        if (indexed.Count == 0)
        {
            return WorkItemMetadataOutcome.Empty;
        }

        if (indexed.All(item => item.Results.Count == 0))
        {
            return new WorkItemMetadataOutcome(false, [], indexed);
        }

        var store = scheduler.Store;
        var ownsBatch = batchId is null;
        var effectiveBatch = batchId ?? store.BeginBatch().BatchId;
        var stored = false;
        var failures = new List<string>();
        try
        {
            var now = timeProvider.GetUtcNow();
            var entryFingerprint = MediaSourceFingerprint.ForCatalogEntry(entry, catalog);
            foreach (var item in indexed)
            {
                var fingerprint = MediaSourceFingerprint.Create(
                    entryFingerprint, item.Name, item.SizeBytes, item.ModifiedUtc);
                var priority = item.Results.Count;
                foreach (var result in item.Results)
                {
                    priority--;
                    if (result.Failed)
                    {
                        var reason = string.IsNullOrWhiteSpace(result.FailureReason)
                            ? result.TimedOut ? "metadata provider timed out" : "metadata provider failed"
                            : $"metadata provider failed: {result.FailureReason}";
                        failures.Add($"Archive '{entry.Name}', member '{item.Name}': {reason}.");
                        if (result.Properties is not { Count: > 0 }) continue;
                    }

                    if (result.Properties is null)
                    {
                        continue;
                    }

                    var descriptor = result.Descriptor;
                    var record = new MediaCacheRecord
                    {
                        Id = MediaCacheRecord.CreateId(fingerprint, result.PluginId, result.PluginVersion,
                            result.Capability, descriptor?.SchemaId, descriptor?.SchemaVersion ?? 0),
                        EntryId = entry.Id,
                        Fingerprint = fingerprint,
                        PluginId = result.PluginId,
                        PluginVersion = result.PluginVersion,
                        Capability = result.Capability,
                        SchemaId = descriptor?.SchemaId,
                        SchemaVersion = descriptor?.SchemaVersion ?? 0,
                        Priority = priority,
                        State = MediaCacheRecordState.Captured,
                        TimedOut = result.TimedOut,
                        FailureReason = result.Failed ? result.FailureReason : null,
                        CapturedAtUtc = now,
                        LastUsedAtUtc = now,
                        SourceLength = item.SizeBytes,
                        Metadata = MediaMetadataValueRecord.FromProperties(result.Properties),
                        SchemaFields = MediaMetadataFieldRecord.FromKeys(result.Properties.Keys)
                    };
                    var artifacts = MediaExtractionScheduler.ReadArtifacts(result, record, store.Policy.MaxArtifactBytesPerRecord);
                    if (artifacts is null)
                    {
                        failures.Add($"Archive '{entry.Name}', member '{item.Name}': preview exceeded the artifact limit.");
                        continue;
                    }

                    record.MetadataBytes = record.CalculateMetadataBytes();
                    store.Stage(effectiveBatch, new MediaCachePayload(record, artifacts));
                    stored = true;
                }
            }

            if (ownsBatch)
            {
                store.PublishBatch(effectiveBatch);
            }

            return new WorkItemMetadataOutcome(stored, failures, indexed);
        }
        catch
        {
            if (ownsBatch)
            {
                store.DiscardBatch(effectiveBatch);
            }

            throw;
        }
    }

    private sealed record WorkItemMetadataOutcome(bool Stored, IReadOnlyList<string> Failures,
        IReadOnlyList<IndexedWorkItem> Items)
    {
        public static WorkItemMetadataOutcome Empty { get; } = new(false, [], []);
    }

    internal static Task<Stream> OpenReadAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            FileBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Task.FromResult(stream);
    }

    /// <summary>Lets the first thumbnail of one entry reach the caller once, whichever selection produced it.</summary>
    private sealed class FirstThumbnailForwarder(IProgress<MediaThumbnail> target)
    {
        private int reported;

        public void Offer(string name, MediaThumbnail thumbnail)
        {
            if (Interlocked.Exchange(ref reported, 1) == 0)
            {
                target.Report(new MediaThumbnail(name, thumbnail.Data, thumbnail.ContentType));
            }
        }
    }

    internal static bool MatchesRecordedTimestamp(CatalogDocument entry, FileInfo file)
    {
        if (!entry.Properties.TryGetValue(KnownPropertyKeys.LastWriteTime, out var raw) || raw is null)
        {
            return true;
        }

        var text = raw.ToString();
        if (string.IsNullOrWhiteSpace(text) ||
            !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var recorded))
        {
            return true;
        }

        return file.LastWriteTimeUtc == recorded.UtcDateTime;
    }

    private static string? ReadString(SkyCD.Documents.Collections.PropertiesCollection properties, string key) =>
        properties.TryGetValue(key, out var value) && value is not null ? value.ToString() : null;

    /// <summary>
    /// Replaces a content-neutral type with a type a detector published from the bytes. A specific stored type
    /// is never overwritten, and disagreement between detectors keeps the original.
    /// </summary>
    private static void RetainCatalogProperties(PropertiesCollection properties, MediaExtractionOutcome outcome)
    {
        foreach (var key in properties.Keys.Where(key =>
                     !string.Equals(key, KnownPropertyKeys.TextExcerpt, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            properties.Remove(key);
        }

        if (properties.GetValueOrDefault(KnownPropertyKeys.TextExcerpt) is string { Length: > 0 }) return;
        properties.Remove(KnownPropertyKeys.TextExcerpt);
        if (!outcome.Reused) return;

        // A cache hit skips the gatherer and leaves its snapshot empty.
        var cachedExcerpt = outcome.Records
            .Where(record => record.State == MediaCacheRecordState.Captured)
            .OrderByDescending(record => record.Priority)
            .SelectMany(record => record.Metadata)
            .Where(value => value.Key == KnownPropertyKeys.TextExcerpt)
            .Select(value => value.Text)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        if (cachedExcerpt is not null) properties[KnownPropertyKeys.TextExcerpt] = cachedExcerpt;
    }

    private static PropertiesCollection CatalogPropertiesForExcerpt(string? excerpt) =>
        string.IsNullOrWhiteSpace(excerpt)
            ? new PropertiesCollection()
            : new PropertiesCollection { [KnownPropertyKeys.TextExcerpt] = excerpt };

    internal static void ApplyDetectedMimeType(CatalogDocument entry, IReadOnlyList<MediaCacheRecord> records)
    {
        if (entry.Type != CatalogDocumentType.File || records.Count == 0)
        {
            return;
        }

        var detected = records
            .Where(record => record.State == MediaCacheRecordState.Captured)
            .Select(ReadDetectedMimeType)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray();
        if (detected.Length == 0 ||
            MediaMimeType.SelectRefined(FileMimeTypeResolver.Resolve(entry), detected) is not { } mimeType)
        {
            return;
        }

        entry.Properties[KnownPropertyKeys.MimeType] = mimeType;
    }

    private static string? ReadDetectedMimeType(MediaCacheRecord record)
    {
        if (!record.SchemaFields.Any(field =>
                string.Equals(field.Key, KnownPropertyKeys.MimeType, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        return record.Metadata
            .Where(value => value.Type == CachedMetadataType.Text &&
                            string.Equals(value.Key, KnownPropertyKeys.MimeType, StringComparison.OrdinalIgnoreCase))
            .Select(value => value.Text)
            .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
    }
}

public enum MediaMetadataSkipReason
{
    None,
    NoSourcePath,
    NoProvider,
    SourceUnavailable,
    SourceChanged,
    Failed
}

internal sealed record IndexedCatalogMember(string Name, long SizeBytes, DateTimeOffset? ModifiedUtc, PropertiesCollection CatalogProperties);

public sealed record MediaMetadataOutcome(string EntryId, bool Stored, MediaMetadataSkipReason SkipReason, string? FailureReason)
{
    internal IReadOnlyList<IndexedCatalogMember> Members { get; init; } = [];

    public static MediaMetadataOutcome Skipped(string entryId, MediaMetadataSkipReason reason) =>
        new(entryId, Stored: false, reason, FailureReason: null);
}

using SkyCD.Core.Catalog;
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
using SkyCD.SDK.Capabilities.Sources.Exceptions;
using SkyCD.SDK.Capabilities.Indexing;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Host.Indexing;
using SkyCD.Plugin.Host.Media;
using SkyCD.Presentation.Operations;
using SkyCD.UI.Localization;
using SkyCD.SDK.Models;

namespace SkyCD.Presentation.MediaCache;

public sealed class MediaMetadataService
{

    private const int FileBufferBytes = 128 * 1024;
    private readonly MediaExtensionManager manager;
    private readonly IndexWorkItemSequence? workItems;
    private readonly IReadOnlyList<ICatalogFileSource> fileSources;
    private readonly IReadOnlySet<string>? secretNames;

    public MediaMetadataService(MediaExtensionManager manager, IndexWorkItemSequence? workItems = null,
        IReadOnlyList<ICatalogFileSource>? fileSources = null, IReadOnlySet<string>? secretNames = null)
    {
        this.manager = manager ?? throw new ArgumentNullException(nameof(manager));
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
        CatalogDocumentRepository repository, string entryId, PropertiesCollection updates, bool preserveAnnotations = false)
    {
        if (updates.Count == 0) return;

        DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            if (repository.Get(entryId) is { } current)
            {
                ApplyCatalogProperties(current.Properties, updates,
                    preserveAnnotations ? current.Properties : null);
                repository.Save(entryId, current);
            }
        });
    }

    internal static void ApplyCatalogProperties(PropertiesCollection properties, IDictionary<string, object?> updates,
        PropertiesCollection? annotations = null)
    {
        foreach (var (key, value) in updates)
        {
            if (annotations is null || !CatalogMetadataProperties.IsUserControlledProperty(key) ||
                !annotations.ContainsKey(key))
            {
                properties[key] = value;
            }
        }
    }

    public async Task<MediaMetadataOutcome> CollectAsync(
        CatalogDocument entry,
        IReadOnlyList<CatalogDocument> catalog,
        IProgress<MediaProgress>? progress = null,
        CancellationToken cancellationToken = default,
        IProgress<MediaThumbnail>? thumbnailProgress = null,
        IOperationProgress? operationProgress = null,
        IDictionary<string, object?>? catalogProperties = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(catalog);
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanCollect)
            return MediaMetadataOutcome.Skipped(entry.Id, MediaMetadataSkipReason.NoProvider);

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

        if (download is null && (file.Length != entry.Size || !MatchesRecordedTimestamp(entry, file)))
        {
            return MediaMetadataOutcome.Skipped(entry.Id, MediaMetadataSkipReason.SourceChanged);
        }

        var gathered = catalogProperties ?? new PropertiesCollection();
        var detectedTypes = new List<string>();
        var stored = false;
        MediaMetadataOutcome? failure = null;
        var pending = thumbnailProgress is null ? null : new FirstThumbnailForwarder(thumbnailProgress);
        var name = entry.Name ?? Path.GetFileName(path);
        foreach (var selection in new[] { MediaProviderSelection.Standard, MediaProviderSelection.OptInMetadata })
        {
            var request = MediaExtractionRequest.ForCatalogEntry(
                entry, token => OpenReadAsync(path, token), catalog, providerSelection: selection,
                temporarySourcePath: download?.Path, sourceSize: download is null ? null : file.Length,
                properties: gathered, sourceContentType: download?.ContentType);
            var limits = selection == MediaProviderSelection.OptInMetadata
                ? new MediaExecutionLimits(SourceBytes: Math.Max(file.Length, 1), Concurrency: 1,
                    TimeoutMilliseconds: int.MaxValue)
                : download is not null ? manager.GetWholeFileReadLimits(file.Length) : null;
            var results = await manager.ProcessAsync(request.Item, request.OpenSource, progress, cancellationToken,
                limits, request.ProviderSelection, request.SourcePath).ConfigureAwait(false);
            var failedGatherer = results.FirstOrDefault(result => result.Failed);
            if (failedGatherer is not null)
            {
                failure ??= new MediaMetadataOutcome(entry.Id, Stored: false,
                    MediaMetadataSkipReason.Failed, failedGatherer.FailureReason);
            }

            detectedTypes.AddRange(results.Where(result => !result.Failed)
                .Select(result => result.Properties?.GetValueOrDefault(KnownPropertyKeys.MimeType))
                .OfType<string>());
            stored |= results.Any(result => !result.Failed || result.Properties is { Count: > 0 });
            if (pending is not null && CatalogMetadataProperties.ReadImage(gathered) is { } preview)
            {
                pending.Offer(name, new MediaThumbnail(name, preview.Bytes, preview.ContentType));
            }
        }

        CatalogMetadataProperties.Normalize(gathered);
        gathered.Remove(KnownPropertyKeys.MimeType);
        if (download is not null)
            gathered[KnownPropertyKeys.MimeType] = download.ContentType;
        else
            ApplyDetectedMimeType(entry, gathered, detectedTypes);
        if (catalogProperties is null)
        {
            ApplyCatalogProperties(entry.Properties, gathered);
        }

        var workItemOutcome = await IndexWorkItemMetadataAsync(entry, path, file, cancellationToken).ConfigureAwait(false);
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
                CatalogMetadataProperties.Create(item.Properties))).ToArray()
        };
    }

    internal bool CanTryRemoteInspection(CatalogDocument entry) =>
        CanCollect && string.IsNullOrWhiteSpace(ReadString(entry.Properties, KnownPropertyKeys.FullName)) &&
        GetInspectionMimeType(entry) is not null;

    private (CatalogItem Record, string MimeType)? ResolveInspection(CatalogDocument entry)
    {
        if (GetInspectionMimeType(entry) is not { } expected)
        {
            return null;
        }

        var record = CatalogItemProjection.Read(entry, secretNames: secretNames);
        if (!Equals(record.Properties.GetValueOrDefault(KnownPropertyKeys.MimeType), expected))
        {
            var properties = new Dictionary<string, object?>(record.Properties, StringComparer.Ordinal)
            {
                [KnownPropertyKeys.MimeType] = expected
            };
            record = record with { Properties = new SkyCD.SDK.Properties.PropertiesCollection(properties) };
        }

        return (record, expected);
    }

    private string? GetInspectionMimeType(CatalogDocument entry)
    {
        if (fileSources.Count == 0 || entry.Type != CatalogDocumentType.File ||
            FileMimeTypeResolver.Resolve(entry) is not { } expected || MediaMimeType.IsGeneric(expected) ||
            ExecutableMimeTypeCatalog.ExecutableMimeTypes.Contains(expected, StringComparer.OrdinalIgnoreCase) ||
            ExecutableMimeTypeCatalog.ExecutableMimeTypes.Contains(
                FileMimeTypeResolver.FromExtension(Path.GetExtension(entry.Name)), StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        return expected;
    }

    private async Task<TemporaryMetadataSource?> TryDownloadForInspectionAsync(CatalogItem record, string mimeType,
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

    private async Task<Stream> OpenInspectionStreamAsync(CatalogItem record, CancellationToken cancellationToken)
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

    private async Task<WorkItemMetadataOutcome> IndexWorkItemMetadataAsync(
        CatalogDocument entry, string path, FileInfo file, CancellationToken cancellationToken)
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

        var failures = indexed.SelectMany(item => item.Results.Where(result => result.Failed)
            .Select(result => $"Archive '{entry.Name}', member '{item.Name}': {result.FailureReason ??
                (result.TimedOut ? "metadata provider timed out" : "metadata provider failed")}.")).ToArray();
        return new WorkItemMetadataOutcome(indexed.Any(item => item.Properties is { Count: > 0 }), failures, indexed);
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
    internal static void ApplyDetectedMimeType(CatalogDocument entry, IDictionary<string, object?> properties,
        IReadOnlyList<string> detectedTypes)
    {
        if (entry.Type == CatalogDocumentType.File && detectedTypes.Count > 0 &&
            MediaMimeType.SelectRefined(FileMimeTypeResolver.Resolve(entry), detectedTypes) is { } mimeType)
        {
            properties[KnownPropertyKeys.MimeType] = mimeType;
        }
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

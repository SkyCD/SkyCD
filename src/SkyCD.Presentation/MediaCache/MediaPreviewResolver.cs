using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SkyCD.Documents;
using SkyCD.UI.Controls.Preview;

namespace SkyCD.Presentation.MediaCache;

/// <summary>
/// Resolves what the catalog browser can display for one entry using stored cache records only. It never
/// opens the original media and never invokes a plugin, so previews and typed metadata stay available
/// while a disc is disconnected and after the producing plugin is disabled or uninstalled.
/// </summary>
public sealed class MediaPreviewResolver
{
    private static readonly string[] TextContentTypes =
    [
        "text/plain",
        "text/markdown",
        "text/csv",
        "text/xml",
        "application/json",
        "application/xml"
    ];

    private readonly IMediaCacheStore? store;
    private readonly TimeProvider timeProvider;

    public MediaPreviewResolver(
        IMediaCacheStore? store = null,
        MediaPreviewDisplayPolicy? policy = null,
        TimeProvider? timeProvider = null)
    {
        this.store = store;
        Policy = policy ?? new MediaPreviewDisplayPolicy();
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>The bounds applied while resolving and decoding.</summary>
    public MediaPreviewDisplayPolicy Policy { get; }

    /// <summary>
    /// Builds the display snapshot of one entry. Captured results win over stale ones, a payload above the
    /// display bound is reported rather than decoded, and a record whose bytes are gone is reported as
    /// missing instead of failing navigation.
    /// </summary>
    /// <remarks>
    /// Synchronous and store-only by design: callers run it on the thread that owns the store so no
    /// background read can outlive a closed catalog database. Only decoding belongs off that thread.
    /// </remarks>
    /// <param name="entry">The selected entry, or null when nothing is selected.</param>
    /// <param name="markServed">
    /// Whether serving this entry should protect its record from LRU eviction. Browser thumbnails pass
    /// false, because realizing a row while scrolling is not the same as the user opening the item.
    /// </param>
    public EntryPreviewSnapshot Resolve(CatalogDocument? entry, bool markServed = true)
    {
        if (entry is null || string.IsNullOrWhiteSpace(entry.Id))
        {
            return EntryPreviewSnapshot.NoSelection;
        }

        var records = store?.GetRecordsForEntry(entry.Id) ?? [];
        var fields = MediaEntryMetadataProjection.Project(entry, records);

        if (ResolveCatalogImage(entry, fields, preferCover: true) is { } catalogImage)
        {
            return catalogImage;
        }


        if (records.Count == 0)
        {
            return new EntryPreviewSnapshot
            {
                EntryId = entry.Id,
                State = fields.Count > 0 ? MediaPreviewState.Ready : MediaPreviewState.Unavailable,
                Fields = fields
            };
        }

        var sawMissingArtifact = false;
        var sawOversizedArtifact = false;
        var candidates = new List<(MediaCacheRecord Record, MediaArtifactReference Artifact)>();

        foreach (var record in OrderPreviewRecords(records))
        {
            var artifact = SelectArtifact(record);
            if (artifact is null)
            {
                continue;
            }

            if (artifact.Length > Policy.MaxDecodedArtifactBytes)
            {
                sawOversizedArtifact = true;
                continue;
            }

            if (record.State == MediaCacheRecordState.Missing)
            {
                sawMissingArtifact = true;
                continue;
            }

            candidates.Add((record, artifact));
        }

        // The pane prefers a readable text excerpt over any image the same capture also published.
        var selected = candidates.Find(candidate =>
            ClassifyPayload(candidate.Artifact.ContentType) == PreviewPayloadKind.Text);
        if (selected.Record is null)
        {
            selected = candidates.Count > 0 ? candidates[0] : default;
        }

        if (selected.Record is not null)
        {
            var snapshot = BuildPayloadSnapshot(entry.Id, selected.Record, selected.Artifact, fields);
            if (markServed)
            {
                store?.Touch(selected.Record.Id, timeProvider.GetUtcNow());
            }

            return snapshot;
        }

        return new EntryPreviewSnapshot
        {
            EntryId = entry.Id,
            State = ResolveFallbackState(records, fields, sawMissingArtifact, sawOversizedArtifact),
            FailureReason = ResolveFailureReason(records),
            ProviderId = ResolveProviderId(records),
            Fields = fields
        };
    }

    /// <summary>
    /// Resolves the entry's first displayable image artifact for the list thumbnail, independently of the
    /// pane's preferred payload so an entry can keep a readable text excerpt and still show a page image.
    /// </summary>
    /// <remarks>Store-only and synchronous like <see cref="Resolve"/>; no record is touched for LRU order.</remarks>
    public EntryPreviewSnapshot? ResolveThumbnail(CatalogDocument? entry)
    {
        if (entry is null || string.IsNullOrWhiteSpace(entry.Id))
        {
            return null;
        }

        if (ResolveCatalogImage(entry, [], preferCover: false) is { } catalogImage)
        {
            return catalogImage;
        }

        var selected = OrderPreviewRecords(store?.GetRecordsForEntry(entry.Id) ?? [])
            .Where(record => record.State != MediaCacheRecordState.Missing)
            .SelectMany(record => record.Artifacts
                .OrderBy(artifact => artifact.Key, StringComparer.Ordinal)
                .Select(artifact => (Record: record, Artifact: artifact)))
            .Where(candidate => !string.IsNullOrWhiteSpace(candidate.Artifact.Key) &&
                candidate.Artifact.Length <= Policy.MaxDecodedArtifactBytes &&
                ClassifyPayload(candidate.Artifact.ContentType) == PreviewPayloadKind.Image)
            .OrderByDescending(candidate => candidate.Artifact.Key == KnownPropertyKeys.Thumbnail)
            .FirstOrDefault();

        return selected.Artifact is { } artifact
            ? BuildPayloadSnapshot(entry.Id, selected.Record, artifact, [])
            : null;
    }

    /// <summary>Reads the stored bytes of a resolved payload; false when the payload is unavailable.</summary>
    public bool TryReadPayload(EntryPreviewSnapshot snapshot, out byte[] data)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.CatalogImage is { } image)
        {
            data = image;
            return true;
        }

        data = [];

        if (snapshot.RecordId is null || snapshot.Artifact is null)
        {
            return false;
        }

        return store is not null && store.TryReadArtifact(snapshot.RecordId, snapshot.Artifact.Key, out data!);
    }

    private EntryPreviewSnapshot? ResolveCatalogImage(CatalogDocument entry, IReadOnlyList<MediaMetadataFieldView> fields, bool preferCover)
    {
        if (CatalogMetadataProperties.ReadImage(entry.Properties, preferCover) is not { } image ||
            image.Bytes.LongLength > Policy.MaxDecodedArtifactBytes)
        {
            return null;
        }

        return new EntryPreviewSnapshot
        {
            EntryId = entry.Id,
            RecordId = MediaCacheHashing.Sha256Hex(image.Bytes),
            State = MediaPreviewState.Ready,
            PayloadKind = PreviewPayloadKind.Image,
            CatalogImage = image.Bytes,
            Artifact = new MediaArtifactReference
            {
                Key = image.Key,
                ContentType = image.ContentType,
                Length = image.Bytes.LongLength
            },
            Fields = fields
        };
    }

    private EntryPreviewSnapshot BuildPayloadSnapshot(
        string entryId,
        MediaCacheRecord record,
        MediaArtifactReference artifact,
        IReadOnlyList<MediaMetadataFieldView> fields)
    {
        var kind = ClassifyPayload(artifact.ContentType);
        string? text = null;
        var truncated = false;

        if (kind == PreviewPayloadKind.Text && store is not null && store.TryReadArtifact(record.Id, artifact.Key, out var bytes))
        {
            (text, truncated) = DecodeBoundedText(bytes, Policy.MaxTextPreviewCharacters);
        }

        return new EntryPreviewSnapshot
        {
            EntryId = entryId,
            State = record.State == MediaCacheRecordState.Captured
                ? MediaPreviewState.Ready
                : MediaPreviewState.Stale,
            PayloadKind = text is null && kind == PreviewPayloadKind.Text ? PreviewPayloadKind.None : kind,
            RecordId = record.Id,
            Artifact = artifact,
            ProviderId = record.PluginId,
            CapturedAtUtc = record.CapturedAtUtc,
            TextPreview = text,
            IsTextPreviewTruncated = truncated,
            Fields = fields
        };
    }

    private static MediaPreviewState ResolveFallbackState(
        IReadOnlyList<MediaCacheRecord> records,
        IReadOnlyList<MediaMetadataFieldView> fields,
        bool sawMissingArtifact,
        bool sawOversizedArtifact)
    {
        if (fields.Count > 0)
        {
            if (fields.All(field => field.IsFailed))
            {
                return MediaPreviewState.Failed;
            }

            return fields.All(field => field.Origin == MediaMetadataOrigin.Captured && field.IsFromStaleRecord)
                ? MediaPreviewState.Stale
                : MediaPreviewState.Ready;
        }

        if (sawMissingArtifact || records.Any(record => record.State == MediaCacheRecordState.Missing))
        {
            return MediaPreviewState.MissingArtifact;
        }

        if (sawOversizedArtifact)
        {
            return MediaPreviewState.TooLarge;
        }

        if (records.Any(record => record.State == MediaCacheRecordState.Failed))
        {
            return MediaPreviewState.Failed;
        }

        if (records.Any(record => record.State == MediaCacheRecordState.Unsupported))
        {
            return MediaPreviewState.Unsupported;
        }

        return records.All(record => record.State == MediaCacheRecordState.Stale)
            ? MediaPreviewState.Stale
            : MediaPreviewState.Unavailable;
    }

    private static string? ResolveFailureReason(IReadOnlyList<MediaCacheRecord> records) => records
        .Where(record => record.State == MediaCacheRecordState.Failed && !string.IsNullOrWhiteSpace(record.FailureReason))
        .OrderByDescending(record => record.CapturedAtUtc)
        .Select(record => record.FailureReason)
        .FirstOrDefault();

    private static string? ResolveProviderId(IReadOnlyList<MediaCacheRecord> records) => records
        .OrderBy(StateRank)
        .ThenByDescending(record => record.Priority)
        .Select(record => record.PluginId)
        .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));

    /// <summary>Preview-bearing records first, current before superseded, highest priority provider first.</summary>
    private static IEnumerable<MediaCacheRecord> OrderPreviewRecords(IReadOnlyList<MediaCacheRecord> records) => records
        .Where(record => record.State is MediaCacheRecordState.Captured or MediaCacheRecordState.Stale
            or MediaCacheRecordState.Missing)
        .OrderBy(StateRank)
        .ThenByDescending(record => record.Priority)
        .ThenBy(record => record.PluginId, StringComparer.Ordinal)
        .ThenBy(record => record.Id, StringComparer.Ordinal);

    private static int StateRank(MediaCacheRecord record) => record.State switch
    {
        MediaCacheRecordState.Captured => 0,
        MediaCacheRecordState.Stale => 1,
        _ => 2
    };

    private static MediaArtifactReference? SelectArtifact(MediaCacheRecord record) => record.Artifacts
        .Where(artifact => !string.IsNullOrWhiteSpace(artifact.Key))
        .OrderBy(artifact => artifact.Key, StringComparer.Ordinal)
        .FirstOrDefault();

    private static PreviewPayloadKind ClassifyPayload(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return PreviewPayloadKind.Image;
        }

        var normalized = contentType.Trim();
        if (normalized.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
            TextContentTypes.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            return PreviewPayloadKind.Text;
        }

        return PreviewPayloadKind.Image;
    }

    private static (string Text, bool Truncated) DecodeBoundedText(byte[] bytes, int maxCharacters)
    {
        if (bytes.Length == 0)
        {
            return (string.Empty, false);
        }

        // Invalid bytes are replaced rather than thrown: a truncated capture must still be readable.
        var text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false)
            .GetString(bytes);

        if (text.Length <= maxCharacters)
        {
            return (text, false);
        }

        return (text[..maxCharacters], true);
    }
}

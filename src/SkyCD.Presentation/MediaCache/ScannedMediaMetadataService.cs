using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Presentation.Scanning;

namespace SkyCD.Presentation.MediaCache;

/// <summary>Stages plugin metadata for scanned media roots and their existing children.</summary>
public sealed class ScannedMediaMetadataService(IMediaTargetMetadataProvider provider, IMediaCacheStore store,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider timeProvider = timeProvider ?? TimeProvider.System;

    public bool CanCollect => provider.HasProviders;

    public async Task CollectAsync(IReadOnlyList<CatalogDocument> documents,
        IReadOnlyList<CatalogDocument> catalog, string batchId, CancellationToken cancellationToken)
    {
        var childrenByParent = documents.Where(document => document.Type == CatalogDocumentType.File &&
            document.ParentId is not null).ToLookup(document => document.ParentId!, StringComparer.Ordinal);
        foreach (var root in documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (root.Type == CatalogDocumentType.File) continue;

            var children = childrenByParent[root.Id].ToLookup(child => child.Name, StringComparer.Ordinal);
            var target = MediaTargetFactory.FromCatalogRoot(root);
            if (target.Kind == MediaTargetKind.SourceFolder)
            {
                // A scan without extended directory properties can still have local file addresses.
                var location = childrenByParent[root.Id]
                    .Select(child => child.Properties.TryGetValue(KnownPropertyKeys.FullName, out var value) ? value as string : null)
                    .FirstOrDefault(path => path is not null && Path.IsPathFullyQualified(path));
                if (location is not null)
                    target = target with { Kind = MediaTargetKind.Folder, Location = Path.GetDirectoryName(location) };
            }

            if (string.IsNullOrWhiteSpace(target.Location)) continue;
            var captures = await provider.CaptureAsync(target, cancellationToken).ConfigureAwait(false);

            foreach (var captured in captures)
            {
                // Root-only providers have already supplied their properties during traversal.
                if (captured.IndexedItems.Count == 0) continue;

                if (captured.Properties.Count > 0)
                    Stage(root, captured, captured.Capture.SchemaId, captured.Properties);
                foreach (var item in captured.IndexedItems)
                {
                    if (item.Properties is not { Count: > 0 } properties) continue;
                    foreach (var child in children[item.Name])
                        Stage(child, captured, captured.Capture.SchemaId + ":part", properties);
                }
            }
        }

        void Stage(CatalogDocument document, MediaTargetProviderCapture captured, string schemaId,
            IReadOnlyDictionary<string, object> properties)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fingerprint = MediaSourceFingerprint.ForCatalogEntry(document, catalog);
            store.Stage(batchId, BuildPayload(document.Id, fingerprint, captured, schemaId,
                captured.Capture.SchemaVersion, properties));
        }
    }

    private MediaCachePayload BuildPayload(string entryId, string fingerprint, MediaTargetProviderCapture captured,
        string schemaId, int schemaVersion, IReadOnlyDictionary<string, object> properties)
    {
        var now = timeProvider.GetUtcNow();
        var record = new MediaCacheRecord
        {
            Id = MediaCacheRecord.CreateId(fingerprint, captured.PluginId, captured.PluginVersion,
                captured.Capability, schemaId, schemaVersion),
            EntryId = entryId,
            Fingerprint = fingerprint,
            PluginId = captured.PluginId,
            PluginVersion = captured.PluginVersion,
            Capability = captured.Capability,
            SchemaId = schemaId,
            SchemaVersion = schemaVersion,
            Priority = 0,
            State = MediaCacheRecordState.Captured,
            CapturedAtUtc = now,
            LastUsedAtUtc = now,
            SourceLength = 0,
            Metadata = MediaMetadataValueRecord.FromProperties(properties),
            SchemaFields = MediaMetadataFieldRecord.FromKeys(properties.Keys)
        };

        Dictionary<string, byte[]>? artifacts = null;
        if (properties.TryGetValue(KnownPropertyKeys.CoverImage, out var image) &&
            image is byte[] { Length: > 0 } cover)
        {
            var bytes = (byte[])cover.Clone();
            record.Artifacts.Add(new MediaArtifactReference
            {
                Key = KnownPropertyKeys.CoverImage,
                ContentType = MediaPreviewFormat.Detect(bytes) ?? "application/octet-stream",
                Length = bytes.Length,
                Sha256 = MediaCacheHashing.Sha256Hex(bytes)
            });
            artifacts = new Dictionary<string, byte[]>(StringComparer.Ordinal) { [KnownPropertyKeys.CoverImage] = bytes };
        }

        record.WithRecalculatedSizes();
        return new MediaCachePayload(record, artifacts);
    }

}

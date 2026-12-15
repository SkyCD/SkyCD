using System;
using System.Collections.Generic;
using System.Linq;
using Couchbase.Lite;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents.Repository;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;

namespace SkyCD.Presentation.MediaCache;

internal static class LegacyMediaMetadataMigration
{
    private const string MigrationId = "skycd.catalog_metadata_properties_v1";

    internal static void Apply(CatalogDocumentRepository repository)
    {
        var database = repository.Collection.Database;
        var markers = database.GetDefaultCollection();
        using var existingMarker = markers.GetDocument(MigrationId);
        if (existingMarker is not null || !CouchbaseMediaCacheStore.HasLegacyRecords(database)) return;

        using var legacy = new CouchbaseMediaCacheStore(database);
        DatabaseGate.InBatch(database, () =>
        {
            using var marker = markers.GetDocument(MigrationId);
            if (marker is not null) return;

            foreach (var group in legacy.GetAllRecords()
                         .Where(record => record.State is MediaCacheRecordState.Captured or MediaCacheRecordState.Stale or MediaCacheRecordState.Missing)
                         .GroupBy(record => record.EntryId, StringComparer.Ordinal))
            {
                if (repository.Get(group.Key) is not { } entry) continue;

                var changed = false;
                foreach (var record in group.OrderBy(record => record.State == MediaCacheRecordState.Captured ? 0 : 1)
                             .ThenByDescending(record => record.Priority).ThenByDescending(record => record.CapturedAtUtc))
                {
                    var fields = record.Metadata.Where(value => !string.IsNullOrWhiteSpace(value.Key) && value.GetPayload() is not null)
                        .GroupBy(value => value.Key, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(values => values.Key, values => values.First().GetPayload()!, StringComparer.OrdinalIgnoreCase);
                    foreach (var (key, value) in CatalogMetadataProperties.Create(fields))
                    {
                        changed |= entry.Properties.TryAdd(key, value);
                    }

                    foreach (var artifact in record.Artifacts.Where(artifact =>
                                 artifact.Key is KnownPropertyKeys.Thumbnail or KnownPropertyKeys.CoverImage))
                    {
                        if (entry.Properties.ContainsKey(artifact.Key) ||
                            !legacy.TryReadArtifact(record.Id, artifact.Key, out var bytes) ||
                            MediaPreviewFormat.Detect(bytes) is null)
                        {
                            continue;
                        }

                        entry.Properties[artifact.Key] = bytes;
                        changed = true;
                    }
                }

                if (changed) repository.Save(entry.Id, entry);
            }

            using var complete = new MutableDocument(MigrationId);
            markers.Save(complete);
        });
    }
}

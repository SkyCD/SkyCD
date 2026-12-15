using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.MediaCache.Exceptions;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Indexing;
using SkyCD.Plugin.Host.Media;
using SkyCD.TestSupport;
using Xunit;
using CblDatabase = Couchbase.Lite.Database;

namespace SkyCD.App.Tests;

/// <summary>
/// Covers the offline media cache lifecycle: durable capture, availability without source or plugin,
/// separation from user annotations, invalidation, bounded storage, staged publication and recovery.
/// </summary>
public sealed class MediaCacheLifecycleIntegrationTests : IDisposable
{
    private const string EntryId = "file-track-1";
    private const string SecondEntryId = "file-track-2";
    private const string MediaRootId = "media-root";

    private static readonly byte[] PreviewBytes = [0xff, 0xd8, 0xff, 0xe0];

    private readonly AppDataSandbox sandbox = new();

    private string BundleDirectory => Path.Combine(sandbox.Root, "bundle");

    public void Dispose() => sandbox.Dispose();

    [Fact]
    public async Task ScannedMediaMetadata_StagesRootAndMatchingChildWithCover()
    {
        var (root, entry) = BuildCatalogEntries();
        root.Properties[KnownPropertyKeys.RootDirectory] = Path.GetFullPath("fixture");
        using var database = OpenDatabase();
        using var store = MediaCacheStore.Create(database);
        var manager = new MediaTargetExtensionManager([new("plugin.fixture", "1.0", new ScannedMediaGatherer())]);
        var service = new ScannedMediaMetadataService(manager, store);
        CatalogDocument[] documents = [root, entry];
        var batch = store.BeginBatch().BatchId;

        Assert.Empty(await manager.CapturePropertiesAsync(new MediaTarget(MediaTargetKind.Volume), CancellationToken.None));
        Assert.True(service.CanCollect);
        await service.CollectAsync(documents, documents, batch, CancellationToken.None);

        Assert.Equal(2, store.GetStagedRecords(batch).Count);
        Assert.Empty(store.GetRecordsForEntry(entry.Id));
        store.PublishBatch(batch);
        var rootRecord = Assert.Single(store.GetRecordsForEntry(root.Id));
        var trackRecord = Assert.Single(store.GetRecordsForEntry(entry.Id));
        Assert.Equal("Scanned medium", Assert.Single(rootRecord.Metadata).Text);
        Assert.Contains(trackRecord.Metadata, field => field.Key == KnownPropertyKeys.Title && field.Text == "Scanned child");
        Assert.True(store.TryReadArtifact(trackRecord.Id, KnownPropertyKeys.CoverImage, out var cover));
        Assert.Equal(PreviewBytes, cover);
    }

    private sealed class ScannedMediaGatherer : IMetadataGatherer
    {
        public string SourceId => "scanned.fixture";
        public string DisplayName => "Scanned fixture";
        public bool IsSupported(MetadataGatheringInput input) => input.MediaRoot is not null && input.IndexQueue is not null;

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken) => Task.FromResult(MetadataGatheringResult.Skip(SourceId));

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            properties[KnownPropertyKeys.Title] = "Scanned medium";
            input.IndexQueue!.Enqueue(new IndexWorkItemSet([
                new IndexWorkItem("track.mp3", 0, static _ => Task.FromResult(Stream.Null))
                {
                    Properties = new Dictionary<string, object>
                    {
                        [KnownPropertyKeys.Title] = "Scanned child",
                        [KnownPropertyKeys.CoverImage] = PreviewBytes
                    }
                },
                new IndexWorkItem("unmatched", 0, static _ => Task.FromResult(Stream.Null))
            ]));
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }

    [Fact]
    public async Task CapturedPreviewsAndMetadata_SurviveReopen_WithoutSourceOrPlugins()
    {
        using (var database = OpenDatabase())
        {
            var catalog = CreateCatalogRepository(database);
            var (_, entry) = SeedCatalog(catalog);
            using var store = MediaCacheStore.Create(database);
            var scheduler = CreateScheduler(
                store,
                Provider("plugin.audio", "1.0.0", new FakeAudioMetadataCapability()),
                Provider("plugin.preview", "1.0.0", new FakePreviewCapability()));

            var outcome = await ExtractAsync(scheduler, entry, catalog.GetAll());

            Assert.True(outcome.Published);
            Assert.False(outcome.Reused);
            Assert.Equal(2, outcome.Records.Count);
            Assert.All(outcome.Records, record => Assert.Equal(MediaCacheRecordState.Captured, record.State));
        }

        // Reopened catalog: the media is disconnected and no plugin is registered any more.
        using (var database = OpenDatabase())
        {
            using var store = MediaCacheStore.Create(database);
            var records = store.GetRecordsForEntry(EntryId);

            Assert.Equal(2, records.Count);
            Assert.All(records, record => Assert.Equal(MediaCacheRecordState.Captured, record.State));

            var metadata = records.Single(record => record.Metadata.Count > 0);
            Assert.Equal("captured comment", metadata.Metadata.Single(value => value.Key == "Comments").Text);
            Assert.Equal(320_000L, metadata.Metadata.Single(value => value.Key == KnownPropertyKeys.Bitrate).Integer);
            Assert.Null(metadata.SchemaFields.Single(field => field.Key == KnownPropertyKeys.Bitrate).Unit);

            var preview = records.Single(record => record.Artifacts.Count > 0);
            Assert.True(store.TryReadArtifact(preview.Id, KnownPropertyKeys.Thumbnail, out var data));
            Assert.Equal(PreviewBytes, data);
            Assert.Equal(Sha256(PreviewBytes), preview.Artifacts[0].Sha256);

            var fields = MediaEntryMetadataProjection.Project(null, records);
            Assert.Equal("captured comment", fields.Single(field => field.Key == "Comments").Value);
            Assert.Equal(MediaMetadataOrigin.Captured, fields.Single(field => field.Key == KnownPropertyKeys.Bitrate).Origin);
        }
    }

    [Fact]
    public async Task CapturedResultsStayReadable_AfterTheProducingPluginIsUninstalled()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);

        var capturing = CreateScheduler(store, Provider("plugin.audio", "1.0.0", new FakeAudioMetadataCapability()));
        await ExtractAsync(capturing, entry, catalog.GetAll());
        var captured = Assert.Single(store.GetRecordsForEntry(EntryId));

        // The plugin is uninstalled: no provider matches the source any more.
        var withoutPlugin = CreateScheduler(store);
        var outcome = await ExtractAsync(withoutPlugin, entry, catalog.GetAll(), forceRefresh: true);

        var records = store.GetRecordsForEntry(EntryId);
        Assert.Equal(2, records.Count);

        var marker = records.Single(record => record.State == MediaCacheRecordState.Unsupported);
        Assert.Equal(MediaCacheRecord.HostPluginId, marker.PluginId);
        Assert.Equal(MediaCacheRecord.UnsupportedCapability, marker.Capability);

        var stale = records.Single(record => record.State == MediaCacheRecordState.Stale);
        Assert.Equal(captured.Id, stale.Id);
        Assert.Equal("captured comment", stale.Metadata.Single(value => value.Key == "Comments").Text);
        Assert.Contains(stale.Id, outcome.SupersededRecords.Select(record => record.Id));

        var fields = MediaEntryMetadataProjection.Project(entry, records);
        Assert.Equal("captured comment", fields.Single(field => field.Key == "Comments").Value);
        Assert.True(fields.Single(field => field.Key == "Comments").IsFromStaleRecord);
        Assert.Empty(MediaEntryMetadataProjection.Project(entry, records, includeStaleRecords: false));
    }

    [Fact]
    public async Task MarkSuperseded_KeepsOtherPluginResultsCaptured()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);

        var item = new MediaScanItem(".mp3", "audio/mpeg", entry.Size);
        var both = CreateScheduler(
            store,
            Provider("plugin.audio", "1.0.0", new FakeAudioMetadataCapability()),
            Provider("plugin.tags", "1.0.0", new FakeAudioMetadataCapability { SchemaId = "fake.tags" }));
        await ExtractAsync(both, entry, catalog.GetAll());
        Assert.Equal(2, store.GetRecordsForEntry(EntryId).Count(record => record.State == MediaCacheRecordState.Captured));

        // Only plugin.tags is still installed.
        var remaining = CreateScheduler(store, Provider("plugin.tags", "1.0.0", new FakeAudioMetadataCapability { SchemaId = "fake.tags" }));
        var superseded = remaining.MarkSuperseded(EntryId, item);

        var stale = Assert.Single(superseded);
        Assert.Equal("plugin.audio", stale.PluginId);
        Assert.Equal(MediaCacheRecordState.Stale, store.GetRecord(stale.Id)!.State);
        Assert.Equal(
            MediaCacheRecordState.Captured,
            store.GetRecordsForEntry(EntryId).Single(record => record.PluginId == "plugin.tags").State);
    }

    [Fact]
    public async Task RefreshExtraction_NeverOverwritesUserAnnotations()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, seeded) = SeedCatalog(catalog);
        var entry = AddUserAnnotations(
            catalog,
            seeded,
            ("Comments", "user comment"),
            ("Tags", "rock, 90s"),
            ("CustomRating", "5"));
        using var store = MediaCacheStore.Create(database);

        var first = CreateScheduler(store, Provider("plugin.audio", "1.0.0", new FakeAudioMetadataCapability()));
        await ExtractAsync(first, entry, catalog.GetAll());

        // A refresh that captures a different comment for the same key.
        var second = CreateScheduler(
            store,
            Provider("plugin.audio", "1.0.0", new FakeAudioMetadataCapability { Comment = "second capture" }));
        await ExtractAsync(second, entry, catalog.GetAll(), forceRefresh: true);

        var stored = catalog.Get(EntryId);
        Assert.NotNull(stored);
        Assert.Equal("user comment", stored!.Properties["Comments"]);
        Assert.Equal("rock, 90s", stored.Properties["Tags"]);
        Assert.Equal("5", stored.Properties["CustomRating"]);

        var fields = MediaEntryMetadataProjection.Project(stored, store.GetRecordsForEntry(EntryId));
        var comments = fields.Single(field => field.Key == "Comments");
        Assert.Equal(MediaMetadataOrigin.UserEdited, comments.Origin);
        Assert.Equal("user comment", comments.Value);
        Assert.Equal("second capture", comments.CapturedValue);
        Assert.True(comments.IsUserEdited);

        var bitrate = fields.Single(field => field.Key == KnownPropertyKeys.Bitrate);
        Assert.Equal(MediaMetadataOrigin.Captured, bitrate.Origin);
        Assert.Equal(320_000L, bitrate.Value);
        Assert.Null(bitrate.Unit);

        Assert.Equal(MediaMetadataOrigin.UserEdited, fields.Single(field => field.Key == "Tags").Origin);
        Assert.Equal(MediaMetadataOrigin.UserEdited, fields.Single(field => field.Key == "CustomRating").Origin);
        Assert.DoesNotContain(fields, field => field.Key == KnownPropertyKeys.FullName);
        Assert.DoesNotContain(fields, field => field.Key == KnownPropertyKeys.LastWriteTime);
    }

    [Fact]
    public async Task PluginVersionChange_CapturesANewRecord_AndKeepsThePreviousOneStale()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);

        var v1 = new FakeAudioMetadataCapability { Comment = "v1 comment" };
        await ExtractAsync(CreateScheduler(store, Provider("plugin.audio", "1.0.0", v1)), entry, catalog.GetAll());
        Assert.Equal(1, v1.ExtractCount);

        var v2 = new FakeAudioMetadataCapability { Comment = "v2 comment" };
        var outcome = await ExtractAsync(CreateScheduler(store, Provider("plugin.audio", "2.0.0", v2)), entry, catalog.GetAll());

        Assert.False(outcome.Reused);
        Assert.Equal(1, v2.ExtractCount);

        var records = store.GetRecordsForEntry(EntryId);
        Assert.Equal(2, records.Count);
        Assert.Equal("v2 comment", records.Single(r => r.State == MediaCacheRecordState.Captured).Metadata.Single(v => v.Key == "Comments").Text);
        Assert.Equal("v1 comment", records.Single(r => r.State == MediaCacheRecordState.Stale).Metadata.Single(v => v.Key == "Comments").Text);

        // The current value wins the projection even though the stale one is still stored.
        var fields = MediaEntryMetadataProjection.Project(entry, records);
        Assert.Equal("v2 comment", fields.Single(field => field.Key == "Comments").Value);

        // A third pass with an unchanged provider reuses the cache and runs no plugin.
        var reuse = await ExtractAsync(CreateScheduler(store, Provider("plugin.audio", "2.0.0", v2)), entry, catalog.GetAll());
        Assert.True(reuse.Reused);
        Assert.Equal(1, v2.ExtractCount);
        Assert.Equal(2, store.GetRecordsForEntry(EntryId).Count);
    }

    [Fact]
    public async Task ChangedSourceFingerprint_InvalidatesTheCachedResult()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, seeded) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);
        var capability = new FakeAudioMetadataCapability();
        var scheduler = CreateScheduler(store, Provider("plugin.audio", "1.0.0", capability));

        await ExtractAsync(scheduler, seeded, catalog.GetAll());
        var originalFingerprint = MediaSourceFingerprint.ForCatalogEntry(seeded, catalog.GetAll());

        // The same file re-scanned with a different size is a different source.
        var resized = new CatalogDocument
        {
            Id = seeded.Id,
            Name = seeded.Name,
            ParentId = seeded.ParentId,
            Type = seeded.Type,
            Size = 65,
            Properties = new PropertiesCollection(seeded.Properties)
        };
        catalog.Save(resized.Id, resized);

        await ExtractAsync(scheduler, resized, catalog.GetAll());

        var records = store.GetRecordsForEntry(EntryId);
        Assert.Equal(2, records.Count);
        Assert.Equal(MediaCacheRecordState.Stale, records.Single(r => r.Fingerprint == originalFingerprint).State);
        Assert.Equal(2, capability.ExtractCount);
        Assert.Single(store.GetRecordsForFingerprint(originalFingerprint));
    }

    [Fact]
    public async Task FailedRefresh_KeepsThePreviouslyCapturedResult()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);

        var audio = new FakeAudioMetadataCapability();
        var preview = new FakePreviewCapability();
        await ExtractAsync(
            CreateScheduler(store, Provider("plugin.audio", "1.0.0", audio), Provider("plugin.preview", "1.0.0", preview)),
            entry,
            catalog.GetAll());

        preview.Fail = true;
        var outcome = await ExtractAsync(
            CreateScheduler(store, Provider("plugin.audio", "1.0.0", audio), Provider("plugin.preview", "1.0.0", preview)),
            entry,
            catalog.GetAll(),
            forceRefresh: true);

        Assert.Equal(1, outcome.PreservedRecordCount);
        var records = store.GetRecordsForEntry(EntryId);
        Assert.Equal(2, records.Count);
        Assert.All(records, record => Assert.Equal(MediaCacheRecordState.Captured, record.State));

        var previewRecord = records.Single(record => record.Artifacts.Count > 0);
        Assert.True(store.TryReadArtifact(previewRecord.Id, KnownPropertyKeys.Thumbnail, out var data));
        Assert.Equal(PreviewBytes, data);
    }

    [Fact]
    public async Task UnavailableSource_KeepsCapturedResults_AndIsReported()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);

        var capability = new FakeAudioMetadataCapability { ReadsSource = true };
        var scheduler = CreateScheduler(store, Provider("plugin.audio", "1.0.0", capability));
        await ExtractAsync(scheduler, entry, catalog.GetAll());

        // The disc is gone: opening the source fails when the gatherer first requests bytes.
        var outcome = await ExtractAsync(
            scheduler,
            entry,
            catalog.GetAll(),
            forceRefresh: true,
            openSource: _ => throw new IOException("The device is not ready."));

        Assert.True(outcome.SourceUnavailable);
        Assert.False(outcome.Published);
        Assert.Equal(1, outcome.PreservedRecordCount);

        var record = Assert.Single(store.GetRecordsForEntry(EntryId));
        Assert.Equal(MediaCacheRecordState.Captured, record.State);
        Assert.Equal("captured comment", record.Metadata.Single(value => value.Key == "Comments").Text);
        Assert.DoesNotContain(store.GetAllRecords(), stored => stored.State == MediaCacheRecordState.Failed);
    }

    [Fact]
    public async Task FailedExtraction_WithoutCachedData_IsRecordedAndCanRecoverLater()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);

        var capability = new FakeAudioMetadataCapability { Fail = true };
        var scheduler = CreateScheduler(store, Provider("plugin.audio", "1.0.0", capability));
        await ExtractAsync(scheduler, entry, catalog.GetAll());

        var failed = Assert.Single(store.GetRecordsForEntry(EntryId));
        Assert.Equal(MediaCacheRecordState.Failed, failed.State);
        Assert.Equal("failed", failed.FailureReason);
        Assert.False(failed.TimedOut);
        Assert.Empty(failed.Metadata);

        // The provider recovers on a later pass without any forced refresh.
        capability.Fail = false;
        await ExtractAsync(scheduler, entry, catalog.GetAll());

        var recovered = Assert.Single(store.GetRecordsForEntry(EntryId));
        Assert.Equal(failed.Id, recovered.Id);
        Assert.Equal(MediaCacheRecordState.Captured, recovered.State);
        Assert.Null(recovered.FailureReason);
    }

    [Fact]
    public async Task FailedExtraction_PublishesPartialPropertiesAndRetriesOnTheNextPass()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);
        var capability = new FakeAudioMetadataCapability { FailAfterComment = true };
        var scheduler = CreateScheduler(store, Provider("plugin.audio", "1.0.0", capability));

        await ExtractAsync(scheduler, entry, catalog.GetAll());

        var partial = Assert.Single(store.GetRecordsForEntry(EntryId));
        Assert.Equal(MediaCacheRecordState.Captured, partial.State);
        Assert.Equal("failed", partial.FailureReason);
        Assert.Equal("captured comment", Assert.Single(partial.Metadata).Text);

        capability.FailAfterComment = false;
        await ExtractAsync(scheduler, entry, catalog.GetAll());

        var complete = Assert.Single(store.GetRecordsForEntry(EntryId));
        Assert.Null(complete.FailureReason);
        Assert.Contains(complete.Metadata, value => value.Key == KnownPropertyKeys.Bitrate && value.Integer == 320_000L);
        Assert.Equal(2, capability.ExtractCount);
    }

    [Fact]
    public async Task UnsupportedSource_IsRecordedOnce_AndNotRewrittenOnLaterPasses()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);

        // The only installed provider handles a different container.
        var scheduler = CreateScheduler(store, Provider("plugin.flac", "1.0.0", new FakeFlacMetadataCapability()));
        var first = await ExtractAsync(scheduler, entry, catalog.GetAll());

        var marker = Assert.Single(store.GetRecordsForEntry(EntryId));
        Assert.Equal(MediaCacheRecordState.Unsupported, marker.State);
        Assert.Equal(MediaCacheRecord.CreateUnsupportedId(first.Fingerprint), marker.Id);
        Assert.True(first.Published);

        var second = await ExtractAsync(scheduler, entry, catalog.GetAll());
        Assert.True(second.Reused);
        Assert.Equal(marker.Id, Assert.Single(store.GetRecordsForEntry(EntryId)).Id);
        Assert.Equal(marker.CapturedAtUtc, Assert.Single(store.GetRecordsForEntry(EntryId)).CapturedAtUtc);
    }

    [Fact]
    public async Task StagedExtraction_BecomesVisibleOnlyWhenTheBatchIsPublished()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);
        var scheduler = CreateScheduler(
            store,
            Provider("plugin.audio", "1.0.0", new FakeAudioMetadataCapability()),
            Provider("plugin.preview", "1.0.0", new FakePreviewCapability()));

        var batch = store.BeginBatch("stage-session-1");
        var outcome = await ExtractAsync(scheduler, entry, catalog.GetAll(), batchId: batch.BatchId);

        Assert.False(outcome.Published);
        Assert.Equal(batch.BatchId, outcome.BatchId);
        Assert.Empty(store.GetAllRecords());
        Assert.Equal(2, store.GetStagedRecords(batch.BatchId).Count);
        Assert.Equal("stage-session-1", store.GetBatch(batch.BatchId)!.SessionId);

        var published = store.PublishBatch(batch.BatchId);

        Assert.Equal(2, published.PublishedRecordCount);
        Assert.Equal(1, published.ArtifactCount);
        Assert.Equal(2, store.GetAllRecords().Count);
        Assert.True(store.GetBatch(batch.BatchId)!.IsPublished);
        Assert.Throws<MediaCacheBatchAlreadyPublishedException>(() => store.PublishBatch(batch.BatchId));
        Assert.Throws<MediaCacheBatchAlreadyPublishedException>(() => store.Stage(batch.BatchId, new MediaCachePayload(store.GetAllRecords()[0])));
    }

    [Fact]
    public async Task DiscardedBatch_LeavesNothingPublished()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);
        var scheduler = CreateScheduler(store, Provider("plugin.audio", "1.0.0", new FakeAudioMetadataCapability()));

        var batch = store.BeginBatch("stage-session-2");
        await ExtractAsync(scheduler, entry, catalog.GetAll(), batchId: batch.BatchId);
        Assert.Single(store.GetStagedRecords(batch.BatchId));

        store.DiscardBatch(batch.BatchId);

        Assert.Empty(store.GetAllRecords());
        Assert.Empty(store.GetStagedRecords(batch.BatchId));
        Assert.True(store.GetBatch(batch.BatchId)!.IsDiscarded);
        Assert.Throws<MediaCacheBatchDiscardedException>(() => store.PublishBatch(batch.BatchId));
        Assert.Throws<MediaCacheBatchNotFoundException>(() => store.GetStagedRecords("missing-batch"));
    }

    [Fact]
    public async Task CancelledExtraction_DiscardsItsOwnBatch()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);
        using var cancellation = new CancellationTokenSource();
        var scheduler = CreateScheduler(store, Provider("plugin.audio", "1.0.0", new CancellingCapability(cancellation)));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ExtractAsync(scheduler, entry, catalog.GetAll(), cancellationToken: cancellation.Token));

        Assert.Empty(store.GetAllRecords());
        var batch = Assert.Single(store.GetBatches());
        Assert.True(batch.IsDiscarded);
        Assert.False(batch.IsPublished);
    }

    [Fact]
    public void Retention_EvictsLeastRecentlyUsedRecords_ToStayWithinTheArtifactBudget()
    {
        using var database = OpenDatabase();
        using var store = new CouchbaseMediaCacheStore(
            database,
            new MediaCacheRetentionPolicy(MaxTotalArtifactBytes: 10, MaxArtifactBytesPerRecord: 8, CompactAfterCleanup: false));

        var now = new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero);
        var oldest = SaveArtifactRecord(store, "entry-1", now.AddDays(-3), now.AddDays(-3));
        var middle = SaveArtifactRecord(store, "entry-2", now.AddDays(-2), now.AddDays(-2));
        var newest = SaveArtifactRecord(store, "entry-3", now.AddDays(-1), now.AddDays(-1));

        Assert.Equal(12, store.GetStatistics().ArtifactBytes);

        var result = store.EnforceRetention(nowUtc: now);

        Assert.Equal(1, result.EvictedRecordsRemoved);
        Assert.Equal(4, result.FreedArtifactBytes);
        Assert.Equal(8, result.RemainingArtifactBytes);
        Assert.Equal(2, result.RemainingRecordCount);
        Assert.Null(store.GetRecord(oldest));
        Assert.NotNull(store.GetRecord(middle));
        Assert.NotNull(store.GetRecord(newest));
    }

    [Fact]
    public void Retention_RemovesOrphanedRecords_AndPrunesStaleRecordsBeforeCapturedOnes()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = new CouchbaseMediaCacheStore(
            database,
            new MediaCacheRetentionPolicy(MaxRecordsPerEntry: 2, CompactAfterCleanup: false));

        var now = new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero);
        SaveMetadataRecord(store, entry.Id, "fingerprint-current", MediaCacheRecordState.Captured, now, "2.0.0");
        SaveMetadataRecord(store, entry.Id, "fingerprint-current", MediaCacheRecordState.Stale, now.AddDays(-1), "1.0.0");
        SaveMetadataRecord(store, entry.Id, "fingerprint-current", MediaCacheRecordState.Stale, now.AddDays(-2), "0.9.0");
        SaveMetadataRecord(store, SecondEntryId, "fingerprint-other", MediaCacheRecordState.Captured, now, "1.0.0");

        // The second entry was deleted from the catalog.
        DeleteCatalogDocument(catalog, SecondEntryId);

        var result = store.EnforceRetention(entryExists: id => catalog.Get(id) is not null, nowUtc: now);

        Assert.Equal(1, result.OrphanedRecordsRemoved);
        Assert.Equal(1, result.EntryCapRecordsRemoved);
        Assert.Empty(store.GetRecordsForEntry(SecondEntryId));

        var remaining = store.GetRecordsForEntry(EntryId);
        Assert.Equal(2, remaining.Count);
        Assert.Contains(remaining, record => record.State == MediaCacheRecordState.Captured);
        Assert.Contains(remaining, record => record.PluginVersion == "1.0.0");

        Assert.Equal(2, store.DeleteRecordsForEntry(EntryId));
        Assert.Empty(store.GetRecordsForEntry(EntryId));
        Assert.Equal(0, store.GetStatistics().RecordCount);
    }

    [Fact]
    public void Retention_RemovesExpiredRecords_WhenAMaximumAgeIsConfigured()
    {
        using var database = OpenDatabase();
        using var store = new CouchbaseMediaCacheStore(
            database,
            new MediaCacheRetentionPolicy(MaxAge: TimeSpan.FromDays(1), CompactAfterCleanup: false));

        var now = new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero);
        var old = SaveMetadataRecord(store, "entry-1", "fingerprint-old", MediaCacheRecordState.Captured, now.AddDays(-10), "1.0.0");
        var recent = SaveMetadataRecord(store, "entry-2", "fingerprint-new", MediaCacheRecordState.Captured, now.AddHours(-1), "1.0.0");

        var result = store.EnforceRetention(nowUtc: now);

        Assert.Equal(1, result.ExpiredRecordsRemoved);
        Assert.Null(store.GetRecord(old));
        Assert.NotNull(store.GetRecord(recent));
    }

    [Fact]
    public async Task OversizedArtifacts_AreRejectedByTheStore_AndRecordedAsFailures()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = new CouchbaseMediaCacheStore(
            database,
            new MediaCacheRetentionPolicy(MaxArtifactBytesPerRecord: 2, CompactAfterCleanup: false));

        var scheduler = CreateScheduler(store, Provider("plugin.preview", "1.0.0", new FakePreviewCapability()));
        await ExtractAsync(scheduler, entry, catalog.GetAll());

        var record = Assert.Single(store.GetRecordsForEntry(EntryId));
        Assert.Equal(MediaCacheRecordState.Failed, record.State);
        Assert.Equal("artifact-limit", record.FailureReason);
        Assert.Empty(record.Artifacts);
        Assert.Equal(0, record.ArtifactBytes);
        Assert.False(store.TryReadArtifact(record.Id, KnownPropertyKeys.Thumbnail, out _));

        var oversized = BuildArtifactRecord("entry-oversized", "fingerprint-oversized", PreviewBytes);
        Assert.Throws<MediaCacheArtifactTooLargeException>(() => store.Save(oversized));
    }

    [Fact]
    public async Task MissingArtifacts_AreDetected_AndRestoredFromAPortableBundle()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);
        var scheduler = CreateScheduler(
            store,
            Provider("plugin.audio", "1.0.0", new FakeAudioMetadataCapability()),
            Provider("plugin.preview", "1.0.0", new FakePreviewCapability()));
        await ExtractAsync(scheduler, entry, catalog.GetAll());

        var exported = await new MediaCacheBundle(store).ExportAsync(BundleDirectory);
        Assert.Equal(2, exported.RecordCount);
        Assert.Equal(1, exported.ArtifactCount);
        Assert.Equal(0, exported.SkippedArtifactCount);
        Assert.True(File.Exists(Path.Combine(BundleDirectory, MediaCacheBundle.ManifestFileName)));
        Assert.True(File.Exists(Path.Combine(BundleDirectory, MediaCacheBundle.ArtifactsDirectoryName, Sha256(PreviewBytes) + ".bin")));

        // Simulate a restored catalog whose artifact storage did not come along.
        var preview = store.GetRecordsForEntry(EntryId).Single(record => record.Artifacts.Count > 0);
        store.DeleteRecord(preview.Id);
        store.Save(new MediaCachePayload(preview));
        Assert.False(store.TryReadArtifact(preview.Id, KnownPropertyKeys.Thumbnail, out _));

        var integrity = store.VerifyArtifacts();
        Assert.Equal(1, integrity.MissingRecordCount);
        Assert.Equal(1, integrity.VerifiedRecordCount);
        Assert.Contains(preview.Id, integrity.MissingRecordIds);
        Assert.Equal(MediaCacheRecordState.Missing, store.GetRecord(preview.Id)!.State);

        var imported = await new MediaCacheBundle(store).ImportAsync(BundleDirectory);
        Assert.Equal(1, imported.RestoredArtifactCount);
        Assert.Equal(0, imported.MissingArtifactCount);
        Assert.Equal(0, imported.IncompleteRecordCount);

        Assert.True(store.TryReadArtifact(preview.Id, KnownPropertyKeys.Thumbnail, out var restored));
        Assert.Equal(PreviewBytes, restored);
        Assert.Equal(MediaCacheRecordState.Captured, store.GetRecord(preview.Id)!.State);
        Assert.Equal(0, store.VerifyArtifacts().MissingRecordCount);
    }

    [Fact]
    public async Task BundleImport_WithoutArtifactFiles_KeepsRecordsAsMissing()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);
        var scheduler = CreateScheduler(store, Provider("plugin.preview", "1.0.0", new FakePreviewCapability()));
        await ExtractAsync(scheduler, entry, catalog.GetAll());

        await new MediaCacheBundle(store).ExportAsync(BundleDirectory);
        File.Delete(Path.Combine(BundleDirectory, MediaCacheBundle.ArtifactsDirectoryName, Sha256(PreviewBytes) + ".bin"));

        var record = Assert.Single(store.GetRecordsForEntry(EntryId));
        store.DeleteRecord(record.Id);

        var imported = await new MediaCacheBundle(store).ImportAsync(BundleDirectory);

        Assert.Equal(1, imported.ImportedRecordCount);
        Assert.Equal(1, imported.MissingArtifactCount);
        Assert.Equal(1, imported.IncompleteRecordCount);
        Assert.Equal(MediaCacheRecordState.Missing, store.GetRecord(record.Id)!.State);
        Assert.Equal(1, store.VerifyArtifacts().MissingRecordCount);

        await Assert.ThrowsAsync<MediaCacheBundleManifestNotFoundException>(
            () => new MediaCacheBundle(store).ImportAsync(Path.Combine(BundleDirectory, "missing")));
    }

    [Fact]
    public async Task Statistics_ReportStateAndSizeCounters()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);
        var scheduler = CreateScheduler(
            store,
            Provider("plugin.audio", "1.0.0", new FakeAudioMetadataCapability()),
            Provider("plugin.preview", "1.0.0", new FakePreviewCapability()));

        await ExtractAsync(scheduler, entry, catalog.GetAll());

        var statistics = store.GetStatistics();
        Assert.Equal(2, statistics.RecordCount);
        Assert.Equal(1, statistics.EntryCount);
        Assert.Equal(2, statistics.CapturedCount);
        Assert.Equal(4, statistics.ArtifactBytes);
        Assert.True(statistics.MetadataBytes > 0);
    }

    [Fact]
    public async Task InMemoryStore_SharesTheDurableStoreLifecycle()
    {
        using var store = new InMemoryMediaCacheStore();
        var catalog = new List<CatalogDocument>();
        var (root, entry) = BuildCatalogEntries();
        catalog.Add(root);
        catalog.Add(entry);

        var scheduler = CreateScheduler(
            store,
            Provider("plugin.audio", "1.0.0", new FakeAudioMetadataCapability()),
            Provider("plugin.preview", "1.0.0", new FakePreviewCapability()));
        await ExtractAsync(scheduler, entry, catalog);

        Assert.Equal(2, store.GetRecordsForEntry(EntryId).Count(record => record.State == MediaCacheRecordState.Captured));
        var preview = store.GetRecordsForEntry(EntryId).Single(record => record.Artifacts.Count > 0);
        Assert.True(store.TryReadArtifact(preview.Id, KnownPropertyKeys.Thumbnail, out var data));
        Assert.Equal(PreviewBytes, data);

        await ExtractAsync(
            CreateScheduler(store, Provider("plugin.audio", "2.0.0", new FakeAudioMetadataCapability()), Provider("plugin.preview", "1.0.0", new FakePreviewCapability())),
            entry,
            catalog);

        var records = store.GetRecordsForEntry(EntryId);
        Assert.Equal(3, records.Count);
        Assert.Equal(2, records.Count(record => record.State == MediaCacheRecordState.Captured));
        Assert.Equal(1, records.Count(record => record.State == MediaCacheRecordState.Stale));

        var cleanup = store.EnforceRetention(new MediaCacheRetentionPolicy(MaxTotalArtifactBytes: 2, CompactAfterCleanup: false));
        Assert.True(cleanup.EvictedRecordsRemoved >= 1);
        Assert.True(store.GetStatistics().ArtifactBytes <= 2);
    }

    [Fact]
    public async Task FormatProbeRejection_StoresOnlyTheAcceptingProvider()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);
        var scheduler = CreateScheduler(
            store,
            Provider("plugin.unity", "1.0.0", new ProbeAudioCapability { Accept = false, SchemaId = "fake.unity" }),
            Provider("plugin.o3de", "1.0.0", new ProbeAudioCapability { Accept = true, SchemaId = "fake.o3de" }));

        var outcome = await ExtractAsync(scheduler, entry, catalog.GetAll());

        var record = Assert.Single(outcome.Records);
        Assert.Equal("plugin.o3de", record.PluginId);
        Assert.Equal(MediaCacheRecordState.Captured, record.State);
        var stored = Assert.Single(store.GetRecordsForEntry(EntryId));
        Assert.Equal("plugin.o3de", stored.PluginId);
        Assert.DoesNotContain(store.GetRecordsForEntry(EntryId), record => record.State == MediaCacheRecordState.Failed);
    }

    [Fact]
    public async Task FormatProbes_SwapWhichProviderCapturesOnReExtraction()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);
        var first = new ProbeAudioCapability { Accept = true, SchemaId = "fake.first", Comment = "first" };
        var scheduler = CreateScheduler(store,
            Provider("plugin.first", "1.0.0", first),
            Provider("plugin.second", "1.0.0", new ProbeAudioCapability { Accept = false, SchemaId = "fake.second" }));

        var initially = await ExtractAsync(scheduler, entry, catalog.GetAll());
        Assert.Equal("plugin.first", Assert.Single(initially.Records).PluginId);

        var swapped = CreateScheduler(store,
            Provider("plugin.first", "1.0.0", new ProbeAudioCapability { Accept = false, SchemaId = "fake.first" }),
            Provider("plugin.second", "1.0.0",
                new ProbeAudioCapability { Accept = true, SchemaId = "fake.second", Comment = "second" }));
        var outcome = await ExtractAsync(swapped, entry, catalog.GetAll(), forceRefresh: true);

        var record = Assert.Single(outcome.Records);
        Assert.Equal("plugin.second", record.PluginId);
        Assert.Equal("second", Assert.Single(record.Metadata).Text);
    }

    [Fact]
    public async Task CacheReuse_DoesNotInvokeFormatProbes()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);
        var capability = new ProbeAudioCapability { Accept = true };
        var scheduler = CreateScheduler(store, Provider("plugin.probe", "1.0.0", capability));

        await ExtractAsync(scheduler, entry, catalog.GetAll());
        Assert.Equal(1, capability.ProbeCount);

        var reused = await ExtractAsync(scheduler, entry, catalog.GetAll());

        Assert.True(reused.Reused);
        Assert.Equal(1, capability.ProbeCount);
    }

    [Fact]
    public async Task FormatProbeRejection_LeavesAnOlderVersionRecordToNormalSupersedeLogic()
    {
        using var database = OpenDatabase();
        var catalog = CreateCatalogRepository(database);
        var (_, entry) = SeedCatalog(catalog);
        using var store = MediaCacheStore.Create(database);
        var capturing = CreateScheduler(store, Provider("plugin.audio", "1.0.0", new FakeAudioMetadataCapability()));
        await ExtractAsync(capturing, entry, catalog.GetAll());
        var captured = Assert.Single(store.GetRecordsForEntry(EntryId));

        var upgraded = CreateScheduler(store,
            Provider("plugin.audio", "2.0.0", new ProbeAudioCapability { Accept = false }));
        var outcome = await ExtractAsync(upgraded, entry, catalog.GetAll(), forceRefresh: true);

        var stale = Assert.Single(store.GetRecordsForEntry(EntryId));
        Assert.Equal(captured.Id, stale.Id);
        Assert.Equal(MediaCacheRecordState.Stale, stale.State);
        Assert.Contains(captured.Id, outcome.SupersededRecords.Select(record => record.Id));
        Assert.DoesNotContain(store.GetRecordsForEntry(EntryId), record => record.State == MediaCacheRecordState.Failed);
    }

    [Fact]
    public void StoreFactory_ResolvesTheCatalogDatabase_FromTheRepositoryManager()
    {
        using var container = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(container);
        var repositoryManager = container.Resolve<RepositoryManager>();

        using var store = MediaCacheStore.Create(repositoryManager);

        Assert.IsType<CouchbaseMediaCacheStore>(store);
        Assert.NotNull(store.GetStatistics());
    }

    private CblDatabase OpenDatabase() =>
        new("media-cache-tests", new DatabaseConfiguration { Directory = sandbox.DatabaseDirectory });

    private static CatalogDocumentRepository CreateCatalogRepository(CblDatabase database)
    {
        var collection = database.GetCollection("catalog", Collection.DefaultScopeName)
                         ?? database.CreateCollection("catalog", Collection.DefaultScopeName);

        var repository = new CatalogDocumentRepository();
        repository.Initialize(typeof(CatalogDocument), "catalog", collection);
        return repository;
    }

    private static (CatalogDocument Root, CatalogDocument Entry) SeedCatalog(CatalogDocumentRepository repository)
    {
        var (root, entry) = BuildCatalogEntries();
        repository.Save(root.Id, root);
        repository.Save(entry.Id, entry);
        return (root, entry);
    }

    private static (CatalogDocument Root, CatalogDocument Entry) BuildCatalogEntries()
    {
        var root = new CatalogDocument
        {
            Id = MediaRootId,
            Name = "Mixtape",
            ParentId = "library",
            Type = CatalogDocumentType.Media
        };

        var entry = new CatalogDocument
        {
            Id = EntryId,
            Name = "track.mp3",
            ParentId = root.Id,
            Type = CatalogDocumentType.File,
            Size = 64,
            Properties = new PropertiesCollection
            {
                [KnownPropertyKeys.FullName] = @"D:\Music\Mixtape\track.mp3",
                [KnownPropertyKeys.LastWriteTime] = new DateTimeOffset(2024, 3, 1, 12, 0, 0, TimeSpan.Zero).ToString("O")
            }
        };

        return (root, entry);
    }

    private static CatalogDocument AddUserAnnotations(
        CatalogDocumentRepository repository,
        CatalogDocument entry,
        params (string Key, string Value)[] annotations)
    {
        var properties = new PropertiesCollection(entry.Properties);
        foreach (var (key, value) in annotations)
        {
            properties[key] = value;
        }

        var updated = new CatalogDocument
        {
            Id = entry.Id,
            Name = entry.Name,
            ParentId = entry.ParentId,
            Type = entry.Type,
            Size = entry.Size,
            ChildrenCount = entry.ChildrenCount,
            ContentsState = entry.ContentsState,
            Status = entry.Status,
            Properties = properties
        };

        repository.Save(updated.Id, updated);
        return updated;
    }

    private static void DeleteCatalogDocument(CatalogDocumentRepository repository, string documentId)
    {
        using var document = repository.Collection.GetDocument(documentId);
        if (document is not null)
        {
            repository.Collection.Delete(document);
        }
    }

    private static MediaExtractionScheduler CreateScheduler(IMediaCacheStore store, params MediaProvider[] providers) =>
        new(new MediaExtensionManager(providers), store);

    private static MediaProvider Provider(string pluginId, string version, IPluginCapability capability) =>
        new(pluginId, version, capability);

    private static Task<Stream> OpenSource(CancellationToken cancellationToken) =>
        Task.FromResult<Stream>(new MemoryStream(new byte[64]));

    private static Task<MediaExtractionOutcome> ExtractAsync(
        MediaExtractionScheduler scheduler,
        CatalogDocument entry,
        IReadOnlyList<CatalogDocument> catalog,
        string? batchId = null,
        bool forceRefresh = false,
        Func<CancellationToken, Task<Stream>>? openSource = null,
        CancellationToken cancellationToken = default) =>
        scheduler.ProcessAsync(
            MediaExtractionRequest.ForCatalogEntry(
                entry,
                openSource ?? OpenSource,
                catalog,
                batchId,
                forceRefresh),
            cancellationToken: cancellationToken);

    private static string SaveArtifactRecord(
        IMediaCacheStore store,
        string entryId,
        DateTimeOffset capturedAtUtc,
        DateTimeOffset lastUsedAtUtc)
    {
        var payload = BuildArtifactRecord(entryId, $"fingerprint-{entryId}", PreviewBytes);
        payload.Record.CapturedAtUtc = capturedAtUtc;
        payload.Record.LastUsedAtUtc = lastUsedAtUtc;
        store.Save(payload);
        return payload.Record.Id;
    }

    private static MediaCachePayload BuildArtifactRecord(string entryId, string fingerprint, byte[] bytes)
    {
        var record = new MediaCacheRecord
        {
            Id = MediaCacheRecord.CreateId(fingerprint, "plugin.preview", "1.0.0", "Preview", "fake.preview", 1),
            EntryId = entryId,
            Fingerprint = fingerprint,
            PluginId = "plugin.preview",
            PluginVersion = "1.0.0",
            Capability = "Preview",
            SchemaId = "fake.preview",
            SchemaVersion = 1,
            State = MediaCacheRecordState.Captured,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            LastUsedAtUtc = DateTimeOffset.UtcNow,
            SourceLength = bytes.Length,
            Artifacts =
            [
                new MediaArtifactReference
                {
                    Key = KnownPropertyKeys.Thumbnail,
                    ContentType = "image/png",
                    Length = bytes.Length,
                    Sha256 = Sha256(bytes)
                }
            ]
        };

        return new MediaCachePayload(record, new Dictionary<string, byte[]> { [KnownPropertyKeys.Thumbnail] = bytes });
    }

    private static string SaveMetadataRecord(
        IMediaCacheStore store,
        string entryId,
        string fingerprint,
        MediaCacheRecordState state,
        DateTimeOffset capturedAtUtc,
        string pluginVersion)
    {
        var record = new MediaCacheRecord
        {
            Id = MediaCacheRecord.CreateId(fingerprint, "plugin.audio", pluginVersion, "Metadata", "fake.audio", 1),
            EntryId = entryId,
            Fingerprint = fingerprint,
            PluginId = "plugin.audio",
            PluginVersion = pluginVersion,
            Capability = "Metadata",
            SchemaId = "fake.audio",
            SchemaVersion = 1,
            State = state,
            CapturedAtUtc = capturedAtUtc,
            LastUsedAtUtc = capturedAtUtc,
            SourceLength = 64,
            Metadata = [new MediaMetadataValueRecord { Key = "Comments", Type = CachedMetadataType.Text, Text = "captured" }]
        };

        store.Save(new MediaCachePayload(record));
        return record.Id;
    }

    private static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private sealed class FakeAudioMetadataCapability : FixtureFileGatherer
    {
        public string SchemaId { get; init; } = "fake.audio";
        public string Comment { get; init; } = "captured comment";
        public bool ReadsSource { get; init; }
        public bool Fail { get; set; }
        public bool FailAfterComment { get; set; }
        public int ExtractCount { get; private set; }

        public override TestFileGathererOptions FileOutput => new TestFileGathererOptions(SchemaId)
        {
            Extensions = [".mp3"],
            ContentTypes = ["audio/mpeg"]
        };

        public override async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            ExtractCount++;
            if (Fail)
            {
                throw new IOException("Private plugin failure");
            }

            if (ReadsSource)
                await input.Stream.ReadExactlyAsync(new byte[1], cancellationToken);

            input.Progress?.Report(new MediaProgress(1));
            properties["Comments"] = Comment;
            if (FailAfterComment) throw new IOException("The bitrate could not be read.");
            return Publish(properties, (KnownPropertyKeys.Bitrate, 320_000L));
        }
    }

    private sealed class ProbeAudioCapability : FixtureFileGatherer
    {
        public bool Accept { get; init; }
        public string SchemaId { get; init; } = "fake.audio";
        public string Comment { get; init; } = "captured comment";
        public int ProbeCount { get; private set; }

        public override TestFileGathererOptions FileOutput => new TestFileGathererOptions(SchemaId, 1) { Extensions = [".mp3"], ContentTypes = ["audio/mpeg"] };

        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            ProbeCount++;
            return Task.FromResult(Accept
                ? Publish(properties, ("Comments", Comment))
                : MetadataGatheringResult.Skip(SourceId));
        }
    }

    private sealed class FakeFlacMetadataCapability : FixtureFileGatherer
    {
        public override TestFileGathererOptions FileOutput => new TestFileGathererOptions("fake.flac", 1) { Extensions = [".flac"], ContentTypes = ["audio/flac"] };

        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken) =>
            Task.FromResult(Publish(properties, ("Channels", 2L)));
    }

    private sealed class FakePreviewCapability : FixtureFileGatherer
    {
        public byte[] Bytes { get; init; } = PreviewBytes;
        public bool Fail { get; set; }

        public override TestFileGathererOptions FileOutput => new TestFileGathererOptions("fake.preview", 1) { Extensions = [".mp3"] };

        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            if (Fail)
            {
                throw new IOException("Private preview failure");
            }

            return Task.FromResult(Publish(properties, (KnownPropertyKeys.Thumbnail, Bytes)));
        }
    }

    private sealed class CancellingCapability(CancellationTokenSource cancellation) : FixtureFileGatherer
    {
        public override TestFileGathererOptions FileOutput => new TestFileGathererOptions("fake.cancel", 1) { Extensions = [".mp3"] };

        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellationToken);
        }
    }
}

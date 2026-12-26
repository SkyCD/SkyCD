using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Scope;
using Couchbase.Lite;
using DryIoc;
using SkyCD.Core.UndoRedo;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.Staging;
using SkyCD.Presentation.Staging.Exceptions;
using SkyCD.Presentation.UndoRedo.Actions;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class ScanStagingPublicationIntegrationTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();

    public void Dispose() => sandbox.Dispose();

    private sealed class TestDatabaseContext(
        Container container,
        RepositoryManager repositoryManager,
        CatalogDocumentRepository catalogRepository) : IDisposable
    {
        public Container Container { get; } = container;
        public RepositoryManager RepositoryManager { get; } = repositoryManager;
        public CatalogDocumentRepository CatalogRepository { get; } = catalogRepository;

        public void Dispose()
        {
            Container.Dispose();
        }
    }

    private TestDatabaseContext OpenRepositories()
    {
        var container = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(container);
        var manager = container.Resolve<RepositoryManager>();
        return new TestDatabaseContext(container, manager, (CatalogDocumentRepository)manager.For<CatalogDocument>());
    }

    private TestDatabaseContext InitializeRepositories()
    {
        var container = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(container);
        var repositoryManager = container.Resolve<RepositoryManager>();
        var catalogRepository = (CatalogDocumentRepository)repositoryManager.For<CatalogDocument>();

        foreach (var entry in catalogRepository.CreateDefaultEntries())
        {
            catalogRepository.Save(entry.Id, entry);
        }

        var appOptionsRepository = (AppOptionsDocumentRepository)repositoryManager.For<AppOptionsDocument>();
        var options = appOptionsRepository.GetOrCreateAppOptions();
        options.AppStartCount = 10;
        appOptionsRepository.Save(AppOptionsDocument.DocumentId, options);

        return new TestDatabaseContext(container, repositoryManager, catalogRepository);
    }

    private sealed class CancelDuringPublicationList(CancellationTokenSource cancellation) : IReadOnlyList<CatalogDocument>
    {
        private readonly CatalogDocument[] documents =
        [
            new() { Id = "cancel-first", Name = "First" },
            new() { Id = "cancel-second", Name = "Second" }
        ];

        public int Count => documents.Length;
        public CatalogDocument this[int index]
        {
            get
            {
                // Indexing occurs in the write loop; enumeration during classification does not cancel.
                if (index == 1) cancellation.Cancel();
                return documents[index];
            }
        }
        public IEnumerator<CatalogDocument> GetEnumerator() => ((IEnumerable<CatalogDocument>)documents).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void CancellationDuringPublication_RollsBackEarlierChunksAfterReopen()
    {
        using (var setup = OpenRepositories())
        {
            using var cancellation = new CancellationTokenSource();
            var documents = new CancelDuringPublicationList(cancellation);
            var history = new UndoRedoHistory();
            Assert.Throws<OperationCanceledException>(() => new CatalogScanPublisher().PublishDirect(
                documents, setup.CatalogRepository,
                new ScanPublishOptions { BatchSize = 1, CancellationToken = cancellation.Token }, history));
            Assert.Empty(setup.CatalogRepository.GetAll());
            Assert.False(history.CanUndo);
        }
        using var reopened = OpenRepositories();
        Assert.Empty(reopened.CatalogRepository.GetAll());
    }

    [Fact]
    public void PublicationFailure_AfterEarlierChunks_RollsBackInsertsAndUpdatesAfterReopen()
    {
        using (var setup = InitializeRepositories())
        {
            var repository = setup.CatalogRepository;
            var before = repository.Get("music")!;
            var update = new CatalogDocument
            {
                Id = "rescan-music",
                Name = before.Name,
                ParentId = before.ParentId,
                Type = before.Type,
                Size = 123
            };
            var inserted = new CatalogDocument { Id = "rollback-new", Name = "New", ParentId = "library" };
            // Save rejects a blank ID after both preceding chunks have already been written.
            var invalid = new CatalogDocument { Id = " ", Name = "Invalid", ParentId = "library" };
            var history = new UndoRedoHistory();
            Assert.Throws<CatalogScanPublicationException>(() => new CatalogScanPublisher().PublishDirect(
                [update, inserted, invalid], repository, new ScanPublishOptions { BatchSize = 1 }, history));
            Assert.Equal(before.Size, repository.Get("music")!.Size);
            Assert.Null(repository.Get(inserted.Id));
            Assert.False(history.CanUndo);
        }

        using var reopened = OpenRepositories();
        Assert.Equal(340L, reopened.CatalogRepository.Get("music")!.ChildrenCount);
        Assert.Equal(0L, reopened.CatalogRepository.Get("music")!.Size);
        Assert.Null(reopened.CatalogRepository.Get("rollback-new"));
    }

    [Fact]
    public void CanceledPublication_PreservesCatalogAndStagedSessionWithoutUndo()
    {
        using var setup = InitializeRepositories();
        var repository = setup.CatalogRepository;
        using var store = new CouchbaseScanStagingStore(repository.Collection.Database);
        var publisher = new CatalogScanPublisher();
        var session = publisher.StartSession(store);
        publisher.StageDocuments(store, session.SessionId,
            [new CatalogDocument { Id = "canceled-new", Name = "New", ParentId = "library" }]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var history = new UndoRedoHistory();
        Assert.Throws<OperationCanceledException>(() => publisher.Publish(store, session.SessionId, repository,
            new ScanPublishOptions { CancellationToken = cancellation.Token }, history));
        Assert.Null(repository.Get("canceled-new"));
        Assert.NotNull(store.GetSession(session.SessionId));
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void RescanOfExistingFolderUpdatesSizesOfEnclosingFolders()
    {
        using var setup = InitializeRepositories();
        var repository = setup.CatalogRepository;
        repository.Save("section", new CatalogDocument
        {
            Id = "section",
            Name = "Section",
            ParentId = "library",
            Type = CatalogDocumentType.Folder
        });

        var folder = new CatalogDocument
        {
            Id = "scan-root",
            Name = "Photos",
            ParentId = "section",
            Type = CatalogDocumentType.Folder,
            Size = 10
        };
        var file = new CatalogDocument
        {
            Id = "scan-file",
            Name = "photo.jpg",
            ParentId = folder.Id,
            Type = CatalogDocumentType.File,
            Size = 10
        };

        var publisher = new CatalogScanPublisher();
        publisher.PublishDirect([folder, file], repository);
        Assert.Equal(10, repository.Get("section")!.Size);
        Assert.Equal(10, repository.Get("library")!.Size);

        var result = publisher.PublishDirect([folder.WithSize(30, true), file.WithSize(30, true)], repository);

        Assert.Equal(0, result.InsertedDocumentsCount);
        Assert.Equal(2, result.UpdatedDocumentsCount);
        Assert.Equal(30, repository.Get(file.Id)!.Size);
        Assert.Equal(30, repository.Get(folder.Id)!.Size);
        Assert.Equal(30, repository.Get("section")!.Size);
        Assert.Equal(30, repository.Get("library")!.Size);
    }

    [Fact]
    public void RescanIncludesRetainedFilesInPersistedFolderTotals()
    {
        using var source = new TestWorkspace();
        Directory.CreateDirectory(source.GetPath("Nested"));
        File.WriteAllBytes(source.GetPath("keep.txt"), new byte[4]);
        File.WriteAllBytes(source.GetPath("rename.txt"), new byte[6]);
        var deletedPath = Path.Combine(source.GetPath("Nested"), "delete.txt");
        File.WriteAllBytes(deletedPath, new byte[6]);

        var scanner = new FolderCatalogScanner();
        var options = new FolderScanOptions(source.Root, MediaName: "Rescanned");
        var publisher = new CatalogScanPublisher();
        string rootId;
        using (var setup = InitializeRepositories())
        {
            var repository = setup.CatalogRepository;
            rootId = publisher.PublishDirect(scanner.Scan(options), repository).RootDocumentId!;

            File.Move(source.GetPath("rename.txt"), source.GetPath("renamed.txt"));
            File.Delete(deletedPath);
            File.WriteAllBytes(source.GetPath("added.txt"), new byte[3]);

            Assert.Equal(rootId, publisher.PublishDirect(scanner.Scan(options), repository).RootDocumentId);
        }

        using var reopened = OpenRepositories();
        var persisted = reopened.CatalogRepository.GetAll();
        var root = Assert.Single(persisted, document => document.Id == rootId);
        var children = persisted.Where(document => document.ParentId == rootId).ToArray();
        Assert.Equal(5, root.ChildrenCount);
        Assert.Equal(children.LongLength, root.ChildrenCount);
        Assert.Equal(25, root.Size);
        Assert.Equal(children.Sum(document => document.Size), root.Size);

        var nested = Assert.Single(children, document => document.Name == "Nested");
        var retained = Assert.Single(persisted, document => document.ParentId == nested.Id);
        Assert.Equal("delete.txt", retained.Name);
        Assert.Equal(1, nested.ChildrenCount);
        Assert.Equal(retained.Size, nested.Size);
    }

    [Fact]
    public void StagingStore_IsolatesStagedDocuments_UntilPublished()
    {
        using var setup = InitializeRepositories();
        var repository = setup.CatalogRepository;
        var initialCount = repository.GetAll().Count;

        using var store = new CouchbaseScanStagingStore(repository.Collection.Database);
        var session = store.CreateSession(sourcePathOrAddress: @"C:\Data\Photos", targetParentId: "library", mediaName: "Photos");

        var doc1 = new CatalogDocument
        {
            Id = $"scan-root-{Guid.NewGuid():N}",
            Name = "Photos",
            ParentId = "library",
            Type = CatalogDocumentType.Folder
        };
        var doc2 = new CatalogDocument
        {
            Id = $"scan-file-{Guid.NewGuid():N}",
            Name = "img01.jpg",
            ParentId = doc1.Id,
            Type = CatalogDocumentType.File,
            Size = 1024
        };

        store.StageDocuments(session.SessionId, [doc1, doc2]);

        // Main repository is untouched
        Assert.Equal(initialCount, repository.GetAll().Count);
        Assert.Null(repository.Get(doc1.Id));
        Assert.Null(repository.Get(doc2.Id));

        // Staged store has documents
        var staged = store.GetStagedDocuments(session.SessionId);
        Assert.Equal(2, staged.Count);
        Assert.Contains(staged, d => d.Name == "Photos");
        Assert.Contains(staged, d => d.Name == "img01.jpg");
    }

    [Fact]
    public void CatalogScanPublisher_PublishesStagedScan_AtomicallyAndCleansUpSession()
    {
        using var setup = InitializeRepositories();
        var repository = setup.CatalogRepository;
        using var store = new CouchbaseScanStagingStore(repository.Collection.Database);

        var publisher = new CatalogScanPublisher();
        var session = publisher.StartSession(store, @"C:\RockAlbums", "library", "RockAlbums");

        var rootDoc = new CatalogDocument
        {
            Id = $"rock-root-{Guid.NewGuid():N}",
            Name = "RockAlbums",
            ParentId = "library",
            Type = CatalogDocumentType.Folder
        };
        var trackDoc = new CatalogDocument
        {
            Id = $"track-{Guid.NewGuid():N}",
            Name = "track.mp3",
            ParentId = rootDoc.Id,
            Type = CatalogDocumentType.File,
            Size = 5000
        };

        publisher.StageDocuments(store, session.SessionId, [rootDoc, trackDoc]);

        var undoHistory = new UndoRedoHistory();
        var result = publisher.Publish(store, session.SessionId, repository, new ScanPublishOptions(), undoHistory);

        Assert.Equal(2, result.PublishedDocumentsCount);
        Assert.Equal(2, result.InsertedDocumentsCount);
        Assert.Equal(0, result.UpdatedDocumentsCount);
        Assert.False(result.IsIncomplete);

        // Verify documents are now in repository
        Assert.NotNull(repository.Get(rootDoc.Id));
        Assert.NotNull(repository.Get(trackDoc.Id));

        // Staging session is dropped
        Assert.Null(store.GetSession(session.SessionId));
        Assert.True(undoHistory.CanUndo);
    }

    [Fact]
    public void CatalogScanPublisher_CancelWithoutKeepingPartial_LeavesCatalogClean()
    {
        using var setup = InitializeRepositories();
        var repository = setup.CatalogRepository;
        var initialCount = repository.GetAll().Count;

        using var store = new CouchbaseScanStagingStore(repository.Collection.Database);
        var publisher = new CatalogScanPublisher();
        var session = publisher.StartSession(store, @"C:\LargeScan", "library", "LargeScan");

        var doc1 = new CatalogDocument { Id = "staged-1", Name = "Doc1", ParentId = "library", Type = CatalogDocumentType.Folder };
        publisher.StageDocuments(store, session.SessionId, [doc1]);

        publisher.CancelSession(store, session.SessionId, keepPartial: false, repository);

        // Main repository untouched
        Assert.Equal(initialCount, repository.GetAll().Count);
        Assert.Null(repository.Get("staged-1"));
    }

    [Fact]
    public void CatalogScanPublisher_CancelWithKeepingPartial_PublishesWithIncompleteMarker()
    {
        using var setup = InitializeRepositories();
        var repository = setup.CatalogRepository;
        using var store = new CouchbaseScanStagingStore(repository.Collection.Database);

        var publisher = new CatalogScanPublisher();
        var session = publisher.StartSession(store, @"C:\PartialScan", "library", "PartialScan");

        var doc1 = new CatalogDocument { Id = "partial-root", Name = "PartialScan", ParentId = "library", Type = CatalogDocumentType.Folder };
        var doc2 = new CatalogDocument { Id = "partial-file", Name = "file1.txt", ParentId = "partial-root", Type = CatalogDocumentType.File };
        publisher.StageDocuments(store, session.SessionId, [doc1, doc2]);

        var result = publisher.CancelSession(
            store,
            session.SessionId,
            keepPartial: true,
            repository,
            new ScanPublishOptions { ErrorSummary = "Cancelled by user" });

        Assert.NotNull(result);
        Assert.True(result.IsIncomplete);
        Assert.Equal(2, result.PublishedDocumentsCount);

        var savedRoot = repository.Get("partial-root");
        Assert.NotNull(savedRoot);
        Assert.Equal(CatalogContentsState.Incomplete, savedRoot.ContentsState);
        Assert.Equal("Cancelled by user", savedRoot.Properties["ScanErrorSummary"]?.ToString());
    }

    [Fact]
    public void CatalogScanPublisher_FailWithKeepingPartial_PublishesWithIncompleteAndErrorSummary()
    {
        using var setup = InitializeRepositories();
        var repository = setup.CatalogRepository;
        using var store = new CouchbaseScanStagingStore(repository.Collection.Database);

        var publisher = new CatalogScanPublisher();
        var session = publisher.StartSession(store, "ftp://example.com/data", "library", "FtpData");

        var doc1 = new CatalogDocument { Id = "ftp-root", Name = "FtpData", ParentId = "library", Type = CatalogDocumentType.NetworkFolder };
        publisher.StageDocuments(store, session.SessionId, [doc1]);

        var result = publisher.FailSession(
            store,
            session.SessionId,
            errorSummary: "Connection timeout after 3 retries",
            keepPartial: true,
            repository);

        Assert.NotNull(result);
        Assert.True(result.IsIncomplete);
        Assert.Equal("Connection timeout after 3 retries", result.ErrorSummary);

        var savedRoot = repository.Get("ftp-root");
        Assert.NotNull(savedRoot);
        Assert.Equal(CatalogContentsState.Incomplete, savedRoot.ContentsState);
        Assert.Equal("Connection timeout after 3 retries", savedRoot.Properties["ScanErrorSummary"]?.ToString());
    }

    [Fact]
    public void CatalogScanPublisher_SuccessfulRetryClearsThePreviousIncompleteState()
    {
        using var setup = InitializeRepositories();
        var repository = setup.CatalogRepository;
        var publisher = new CatalogScanPublisher();
        var partial = new CatalogDocument
        {
            Id = "original",
            Name = "Archive",
            ParentId = "library",
            Type = CatalogDocumentType.Folder,
            Status = "Reviewed",
            Properties = new PropertiesCollection { ["Comments"] = "User note" }
        };
        publisher.PublishDirect([partial], repository, new ScanPublishOptions
        {
            IsIncomplete = true,
            ErrorSummary = "Access denied"
        });
        var before = Assert.IsType<CatalogDocument>(repository.Get(partial.Id));
        Assert.Equal(CatalogContentsState.Incomplete, before.ContentsState);
        Assert.Equal("Access denied", before.Properties["ScanErrorSummary"]);

        var retry = new CatalogDocument
        {
            Id = "retry",
            Name = partial.Name,
            ParentId = partial.ParentId,
            Type = partial.Type
        };
        publisher.PublishDirect([retry], repository);

        var after = Assert.IsType<CatalogDocument>(repository.Get(partial.Id));
        Assert.Null(repository.Get(retry.Id));
        Assert.Equal(CatalogContentsState.Known, after.ContentsState);
        Assert.DoesNotContain("ContentsState", after.Properties.Keys);
        Assert.DoesNotContain("ScanErrorSummary", after.Properties.Keys);
        Assert.Equal("Reviewed", after.Status);
        Assert.Equal("User note", after.Properties["Comments"]);
    }

    [Fact]
    public void UnreadableFolderPersistsIncompleteStateUntilSuccessfulRescan()
    {
        using var source = new TestWorkspace();
        var lockedPath = source.GetPath("locked");
        var fileSystem = new FakeScanFileSystem();
        fileSystem.AddDirectory(source.Root);
        fileSystem.AddFile(source.GetPath("readable.txt"), length: 3);
        fileSystem.AddDirectory(lockedPath);
        fileSystem.AddFile(Path.Combine(lockedPath, "hidden.txt"), length: 5);
        fileSystem.SetEnumerateFailure(lockedPath, () => new UnauthorizedAccessException("Access denied"), failTimes: 2);

        var scanner = new FolderCatalogScanner(fileSystem);
        var options = new FolderScanOptions(source.Root, MediaName: "Permission test",
            Traversal: new ScanTraversalOptions { SkipEmptyFolders = true });
        var publisher = new CatalogScanPublisher();
        string rootId;
        using (var setup = InitializeRepositories())
        {
            rootId = publisher.PublishDirect(scanner.Scan(options), setup.CatalogRepository).RootDocumentId!;
        }

        using var reopened = OpenRepositories();
        var repository = reopened.CatalogRepository;
        var locked = Assert.Single(repository.GetAll(), document => document.Name == "locked");
        Assert.Equal(CatalogContentsState.Incomplete, repository.Get(rootId)!.ContentsState);
        Assert.Equal(CatalogContentsState.Incomplete, locked.ContentsState);
        Assert.Equal("Access denied", locked.Properties["ScanErrorSummary"]);
        Assert.False(locked.HasKnownSize);
        Assert.Contains(repository.GetAll(), document => document.Name == "readable.txt");

        publisher.PublishDirect(scanner.Scan(options), repository);

        Assert.Equal(CatalogContentsState.Known, repository.Get(rootId)!.ContentsState);
        var rescanned = repository.Get(locked.Id)!;
        Assert.Equal(CatalogContentsState.Known, rescanned.ContentsState);
        Assert.False(rescanned.Properties.ContainsKey("ScanErrorSummary"));
        Assert.True(rescanned.HasKnownSize);
        Assert.Contains(repository.GetAll(), document => document.Name == "hidden.txt");
    }

    [Fact]
    public void CatalogEntryMerger_PreservesExistingIdsAndUserMetadata_OnRescan()
    {
        var existingRoot = new CatalogDocument
        {
            Id = "existing-root-id",
            Name = "MyMusic",
            ParentId = "library",
            Type = CatalogDocumentType.Folder,
            Status = "Reviewed",
            Properties = new PropertiesCollection
            {
                ["Comments"] = "User custom comment",
                ["Tags"] = "Rock, 90s",
                ["CustomRating"] = "5"
            }
        };

        var existingTrack = new CatalogDocument
        {
            Id = "existing-track-id",
            Name = "track1.mp3",
            ParentId = "existing-root-id",
            Type = CatalogDocumentType.File,
            Size = 100,
            Properties = new PropertiesCollection
            {
                ["Comments"] = "Best song"
            }
        };

        var stagedRoot = new CatalogDocument
        {
            Id = "new-staged-root-id",
            Name = "MyMusic",
            ParentId = "library",
            Type = CatalogDocumentType.Folder,
            Size = 500,
            ChildrenCount = 2,
            Properties = new PropertiesCollection
            {
                ["ScannedFormat"] = "FAT32"
            }
        };

        var stagedTrack = new CatalogDocument
        {
            Id = "new-staged-track-id",
            Name = "track1.mp3",
            ParentId = "new-staged-root-id",
            Type = CatalogDocumentType.File,
            Size = 200, // Updated size from rescan
            Properties = new PropertiesCollection
            {
                ["Bitrate"] = "320kbps"
            }
        };

        var merger = new CatalogEntryMerger();
        var merged = merger.Merge(
            [stagedRoot, stagedTrack],
            [existingRoot, existingTrack],
            preserveUserMetadata: true);

        Assert.Equal(2, merged.Count);

        var mergedRoot = merged.First(d => d.Name == "MyMusic");
        Assert.Equal("existing-root-id", mergedRoot.Id);
        Assert.Equal("Reviewed", mergedRoot.Status);
        Assert.Equal("User custom comment", mergedRoot.Properties["Comments"]?.ToString());
        Assert.Equal("Rock, 90s", mergedRoot.Properties["Tags"]?.ToString());
        Assert.Equal("5", mergedRoot.Properties["CustomRating"]?.ToString());
        Assert.Equal("FAT32", mergedRoot.Properties["ScannedFormat"]?.ToString());

        var mergedTrack = merged.First(d => d.Name == "track1.mp3");
        Assert.Equal("existing-track-id", mergedTrack.Id);
        Assert.Equal("existing-root-id", mergedTrack.ParentId); // Remapped parent ID!
        Assert.Equal(200, mergedTrack.Size); // Updated size
        Assert.Equal("Best song", mergedTrack.Properties["Comments"]?.ToString());
        Assert.Equal("320kbps", mergedTrack.Properties["Bitrate"]?.ToString());
    }

    [Theory]
    [InlineData("skycd.live_source_type")]
    [InlineData("skycd.live_source_owner")]
    public void CatalogEntryMerger_PreservesLiveSourceIdentityWhenNamesChange(string identityProperty)
    {
        var existing = new CatalogDocument
        {
            Id = "stable-source",
            Name = "Previous name",
            Properties = { ["Comment"] = "Source metadata" }
        };
        var other = new CatalogDocument { Id = "different-source", Name = "New name" };
        var staged = new CatalogDocument
        {
            Id = existing.Id,
            Name = other.Name,
            Properties = { [identityProperty] = "test.source" }
        };

        var result = Assert.Single(new CatalogEntryMerger().Merge([staged], [existing, other]));
        Assert.Equal(existing.Id, result.Id);
        Assert.Equal(staged.Name, result.Name);
        Assert.Equal("Source metadata", result.Properties["Comment"]);
    }

    [Fact]
    public async Task PublishScanAction_UndoAndRedo_WorksAtomically()
    {
        using var setup = InitializeRepositories();
        var repository = setup.CatalogRepository;

        // Existing document before scan
        var existingDoc = new CatalogDocument
        {
            Id = "existing-item",
            Name = "OldName",
            ParentId = "library",
            Type = CatalogDocumentType.Folder,
            Size = 50
        };
        repository.Save(existingDoc.Id, existingDoc);

        // New scanned item
        var insertedDoc = new CatalogDocument
        {
            Id = "new-item",
            Name = "NewScannedItem",
            ParentId = "library",
            Type = CatalogDocumentType.File,
            Size = 100
        };

        // Updated version of existing item
        var updatedDoc = new CatalogDocument
        {
            Id = existingDoc.Id,
            Name = existingDoc.Name,
            ParentId = existingDoc.ParentId,
            Type = existingDoc.Type,
            Size = 500
        };

        // Save updated and inserted
        repository.Save(insertedDoc.Id, insertedDoc);
        repository.Save(updatedDoc.Id, updatedDoc);

        var action = new PublishScanAction(
            repository,
            insertedDocuments: [insertedDoc],
            updatedDocuments: [(existingDoc, updatedDoc)]);

        // 1. Undo
        await action.UndoAsync();

        Assert.Null(repository.Get(insertedDoc.Id));
        var restored = repository.Get(existingDoc.Id);
        Assert.NotNull(restored);
        Assert.Equal(50, restored.Size);

        // 2. Redo
        await action.RedoAsync();

        Assert.NotNull(repository.Get(insertedDoc.Id));
        var redone = repository.Get(existingDoc.Id);
        Assert.NotNull(redone);
        Assert.Equal(500, redone.Size);
    }

    [Fact]
    public void StagingStore_CleanupAbandonedSessions_RemovesOldSessions()
    {
        using var setup = InitializeRepositories();
        var repository = setup.CatalogRepository;
        using var store = new CouchbaseScanStagingStore(repository.Collection.Database);

        var oldSession = store.CreateSession(@"C:\Old", "library", "Old");
        var activeSession = store.CreateSession(@"C:\Active", "library", "Active");

        oldSession.Status = ScanStagingSessionStatus.Abandoned;
        store.UpdateSession(oldSession);

        var cleanedCount = store.CleanupAbandonedSessions(TimeSpan.FromHours(1));
        Assert.True(cleanedCount >= 1);

        Assert.Null(store.GetSession(oldSession.SessionId));
        Assert.NotNull(store.GetSession(activeSession.SessionId));
    }

    [Theory]
    [InlineData("fresh")]
    [InlineData("save")]
    [InlineData("save as")]
    [InlineData("direct edit")]
    public async Task MainWindowViewModel_PublishStagedScan_TracksSavedRevision(string scenario)
    {
        using var setup = InitializeRepositories();
        var repository = setup.CatalogRepository;
        var remote = new CatalogDocument
        {
            Id = "remote",
            Name = "Remote",
            ParentId = "library",
            Type = CatalogDocumentType.NetworkFolder,
            Properties = new PropertiesCollection
            {
                [InternetSourceRefreshSettings.AddressKey] = "sftp://example.invalid/files"
            }
        };
        repository.Save(remote.Id, remote);
        using var viewModel = new MainWindowViewModel(setup.RepositoryManager);
        Assert.False(viewModel.IsDirtyDocument);

        using var store = new CouchbaseScanStagingStore(repository.Collection.Database);
        var session = store.CreateSession(@"C:\StagedUI", "library", "StagedUI");

        var doc1 = new CatalogDocument
        {
            Id = $"ui-root-{Guid.NewGuid():N}",
            Name = "StagedUI",
            ParentId = "library",
            Type = CatalogDocumentType.Folder
        };
        var doc2 = new CatalogDocument
        {
            Id = $"ui-file-{Guid.NewGuid():N}",
            Name = "staged_file.txt",
            ParentId = doc1.Id,
            Type = CatalogDocumentType.File,
            Size = 250
        };

        store.StageDocuments(session.SessionId, [doc1, doc2]);

        var result = await viewModel.PublishStagedScanAsync(store, session.SessionId);
        Assert.NotNull(result);
        Assert.Equal(2, result.PublishedDocumentsCount);

        Assert.True(viewModel.IsDirtyDocument);
        Assert.True(viewModel.CanUndo);
        Assert.Contains(viewModel.BrowserItems, item => item.Name == "StagedUI");

        if (scenario == "save")
        {
            viewModel.CompleteSaveCatalog("catalog.scd");
        }
        else if (scenario == "save as")
        {
            viewModel.CompleteSaveCatalogAs("catalog.scd");
        }
        else if (scenario == "direct edit")
        {
            viewModel.ToggleInternetSourceRefreshCommand.Execute(remote.Id);
            Assert.True(InternetSourceRefreshSettings.IsEnabled(repository.Get(remote.Id)!));
        }

        var savedAfterPublish = scenario is "save" or "save as";
        Assert.Equal(!savedAfterPublish, viewModel.IsSaveEnabled);

        await viewModel.UndoCommand.ExecuteAsync(null);

        Assert.Equal(savedAfterPublish || scenario == "direct edit", viewModel.IsDirtyDocument);
        Assert.DoesNotContain(viewModel.BrowserItems, item => item.Name == "StagedUI");

        await viewModel.RedoCommand.ExecuteAsync(null);

        Assert.Equal(!savedAfterPublish, viewModel.IsDirtyDocument);
        Assert.Contains(viewModel.BrowserItems, item => item.Name == "StagedUI");
    }

    [Fact]
    public void StagingStore_Exceptions_AreThrownOnInvalidOperations()
    {
        using var setup = OpenRepositories();
        using var inMemory = new InMemoryScanStagingStore();
        using var couchbase = new CouchbaseScanStagingStore(setup.CatalogRepository.Collection.Database);

        AssertInvalidSessionBehavior(inMemory);
        AssertInvalidSessionBehavior(couchbase);
    }

    private static void AssertInvalidSessionBehavior(IStagingStore store)
    {
        // 1. Not found
        var missing = Assert.Throws<StagingSessionNotFoundException>(() => store.StageDocuments("non-existent", []));
        Assert.Equal(new StagingSessionNotFoundException("non-existent").Message, missing.Message);
        var missingRead = Assert.Throws<StagingSessionNotFoundException>(() => store.GetStagedDocuments("non-existent"));
        Assert.Equal(new StagingSessionNotFoundException("non-existent").Message, missingRead.Message);

        // 2. Already committed
        var session = store.CreateSession("path", "parent", "name", generationId: "gen-fixed");
        Assert.StartsWith("stage-", session.SessionId, StringComparison.Ordinal);
        Assert.Equal("gen-fixed", session.GenerationId);
        Assert.Equal(ScanStagingSessionStatus.Active, session.Status);
        Assert.Equal(0, session.DocumentsCount);
        session.Status = ScanStagingSessionStatus.Committed;
        store.UpdateSession(session);

        var committed = Assert.Throws<StagingSessionAlreadyCommittedException>(
            () => store.StageDocuments(session.SessionId, []));
        Assert.Equal(new StagingSessionAlreadyCommittedException(session.SessionId).Message, committed.Message);

        // 3. Already closed / cancelled
        var session2 = store.CreateSession("path", "parent", "name");
        Assert.StartsWith("gen-", session2.GenerationId, StringComparison.Ordinal);
        session2.Status = ScanStagingSessionStatus.Cancelled;
        store.UpdateSession(session2);

        var closed = Assert.Throws<StagingSessionAlreadyClosedException>(
            () => store.StageDocuments(session2.SessionId, []));
        Assert.Equal(new StagingSessionAlreadyClosedException(session2.SessionId).Message, closed.Message);
    }
}

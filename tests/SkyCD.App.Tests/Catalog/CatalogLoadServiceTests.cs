using SkyCD.Core.Catalog;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.Presentation.Catalog;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using SkyCD.SDK.Models;
#if MARKETPLACE_CONFORMANCE
using System.IO.Compression;
#endif
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Services;
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.FileFormat.CompressedTextSkyCD;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
#endif
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.ViewModels;
using Xunit;
using SkyCD.TestSupport;
using SkyCD.TestFixtures;

namespace SkyCD.App.Tests;

public sealed class CatalogLoadServiceTests
{
    [Fact]
    public async Task LoadAsync_SynchronousPluginDoesNotBlockCallerAndProgressIsBounded()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateEmptyFile("catalog.tmp");
        using var release = new ManualResetEventSlim();
        var reader = new BlockingReader(release);
        var progress = new RecordingProgress();
        try
        {
            var service = new CatalogLoadService(new FileFormatManager([reader]));
            var task = service.LoadAsync(path, (payload, importing) =>
            {
                importing.Report(20);
                importing.Report(10);
                importing.Report(90);
                return payload;
            }, progress);
            await reader.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(task.IsCompleted);
            Assert.Contains(0, progress.Values);
            release.Set();
            var import = Assert.IsType<CatalogFileImport>(await task.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal("catalog", Assert.Single(import.Records).Name);
            Assert.Equal(progress.Values.Order(), progress.Values);
            Assert.Equal(100, progress.Values.Last());
            Assert.InRange(progress.Values.Count, 1, 102);
            Assert.False(reader.Source!.CanRead);
        }
        finally
        {
            release.Set();
        }
    }

#if MARKETPLACE_CONFORMANCE
    [Fact]
    public async Task SaveAndReopenCscdDoesNotAddLibraryRoot()
    {
        using var workspace = new TestWorkspace();
        var source = Path.Combine(AppContext.BaseDirectory, "FormatFixtures", "catalog-sample.cscd");
        var formats = new FileFormatManager([new LegacyCscdPlugin()]);
        var loader = new CatalogLoadService(formats);
        var saver = new CatalogSaveService(formats);
        var entries = await ReadCatalog(source);
        var initial = entries.Select(entry => (entry.Id, entry.ParentId, entry.Name, entry.Type, entry.Size)).ToArray();
        Assert.Contains(entries, entry => entry.Name == "Doom.exe");

        for (var pass = 1; pass <= 2; pass++)
        {
            var destination = workspace.GetPath($"saved-{pass}.cscd");
            Assert.True(await saver.SaveAsync(destination, entries, [], confirmLoss: null));
            entries = await ReadCatalog(destination);

            Assert.DoesNotContain(entries, entry => entry.Name == "Library");
            Assert.Equal(initial, entries.Select(entry => (entry.Id, entry.ParentId, entry.Name, entry.Type, entry.Size)));
        }

        Task<System.Collections.Generic.IReadOnlyList<CatalogDocument>> ReadCatalog(string path) =>
            loader.LoadWithFormatAsync(path, (payload, formatId, _) =>
                CatalogImport.ExtractCatalogEntriesForFormat(payload, formatId, () => { }), new RecordingProgress());
    }
#endif

    [Fact]
    public async Task Import_RejectsDuplicateJsonIdsBeforeCatalogReplacement()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("duplicate-ids.json");
        await File.WriteAllTextAsync(path, """
            {"schemaVersion":"skycd.catalog.v1","payload":[
              {"nodeId":"library","kind":"folder","name":"Library"},
              {"nodeId":"record","parentId":"library","kind":"file","name":"January.pdf"},
              {"id":"record","parentId":"library","kind":"file","name":"February.pdf"}
            ]}
            """);
        await using var source = File.OpenRead(path);
        var payload = await CatalogImportTests.ReadExportedJsonPayloadAsync(source);
        var replaced = false;

        var error = Assert.Throws<System.Reflection.TargetInvocationException>(() =>
        {
            _ = CatalogImportTests.Extract(payload);
            replaced = true;
        });

        Assert.False(replaced);
        var duplicate = Assert.IsType<DuplicateCatalogEntryIdException>(error.InnerException);
        Assert.Contains("'record'", duplicate.Message);
    }

#if MARKETPLACE_CONFORMANCE
    [Theory]
    [InlineData("binary-sample.scd")]
    [InlineData("text-sample.scd")]
    public async Task LoadAsync_ImportsLegacyCatalogAndBuildsPersistedTree(string file)
    {
        var service = new CatalogLoadService(new FileFormatManager([new LegacyScdBinaryPlugin(), new LegacyScdPlugin()]));
        var progress = new RecordingProgress();
        var count = await service.LoadAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", file), (payload, importing) =>
        {
            var documents = CatalogImportTests.Extract(payload!);
            importing.Report(20);
            CatalogImportTests.Persist(documents);
            importing.Report(90);
            return documents.Count;
        }, progress);
        Assert.Equal(4, count);
        Assert.Equal(progress.Values.Order(), progress.Values);
        Assert.Equal(100, progress.Values.Last());
    }
#endif

#if MARKETPLACE_CONFORMANCE
    [Fact]
    public async Task LoadAsync_ReopensBothNewlySavedScdEncodings()
    {
        using var workspace = new TestWorkspace();
        var formats = new FileFormatManager([new LegacyScdBinaryPlugin(), new LegacyScdPlugin()]);
        var saver = new CatalogSaveService(formats);
        var loader = new CatalogLoadService(formats);
        var folder = new CatalogDocument { Id = "dir", Name = "Folder", Type = CatalogDocumentType.Folder };
        var file = new CatalogDocument { Id = "file", ParentId = folder.Id, Name = "note.txt", Size = 24 };

        foreach (var formatId in new[] { "legacy-scd", "legacy-scd-binary" })
        {
            var path = workspace.GetPath(formatId + ".scd");
            Assert.True(await saver.SaveAsync(path, [folder, file], [], confirmLoss: null, selectedFormatId: formatId));

            var imported = await loader.LoadAsync(path, (payload, _) => CatalogImportTests.Extract(payload!),
                new RecordingProgress());

            Assert.Contains(imported, entry => entry.Name == "note.txt" && entry.Type == CatalogDocumentType.File);
        }
    }
#endif

#if MARKETPLACE_CONFORMANCE
    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    public async Task SaveAndLoadLegacyText_KeepsSizeShapedRootAndNestedDirectoryNames(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("catalog" + extension);
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin()]);
        var media = new CatalogDocument { Id = "media", Name = "[1MB]", Type = CatalogDocumentType.Media };
        var folder = new CatalogDocument
        {
            Id = "folder",
            ParentId = media.Id,
            Name = "[2MB]",
            Type = CatalogDocumentType.Folder
        };
        var file = new CatalogDocument
        {
            Id = "file",
            ParentId = folder.Id,
            Name = "note.txt",
            Type = CatalogDocumentType.File,
            Size = 24
        };

        Assert.True(await new CatalogSaveService(formats).SaveAsync(path, [media, folder, file], [],
            confirmLoss: null, selectedFormatId: formatId));

        var entries = await new CatalogLoadService(formats).LoadAsync(path,
            (payload, _) => CatalogImportTests.Extract(payload!), new RecordingProgress());
        var importedMedia = Assert.Single(entries, entry => entry.Name == media.Name);
        var importedFolder = Assert.Single(entries, entry => entry.Name == folder.Name);
        var importedFile = Assert.Single(entries, entry => entry.Name == file.Name);
        Assert.Equal(3, entries.Count);
        Assert.Null(importedMedia.ParentId);
        Assert.Equal(media.Type, importedMedia.Type);
        Assert.Equal((importedMedia.Id, folder.Type), (importedFolder.ParentId, importedFolder.Type));
        Assert.Equal((importedFolder.Id, file.Type, file.Size),
            (importedFile.ParentId, importedFile.Type, importedFile.Size));
    }
#endif

#if MARKETPLACE_CONFORMANCE
    [Theory]
    [InlineData(false, ".scd")]
    [InlineData(true, ".cscd")]
    public async Task LoadLegacyText_AcceptsHistoricalFileSizePrefixes(bool compressed, string extension)
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("catalog" + extension);
        const string historicalText = """
            [24 Bytes] C:\Games\whole-path.dat
            C:\Games\[48 Bytes] last-segment.dat
            """;
        if (compressed)
        {
            await using var target = File.Create(path);
            await using var deflate = new DeflateStream(target, CompressionLevel.Optimal);
            await using var writer = new StreamWriter(deflate);
            await writer.WriteAsync(historicalText);
        }
        else
        {
            await File.WriteAllTextAsync(path, historicalText);
        }

        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin()]);
        var entries = await new CatalogLoadService(formats).LoadAsync(path,
            (payload, _) => CatalogImportTests.Extract(payload!), new RecordingProgress());
        var folder = Assert.Single(entries, entry => entry.Name == "Games");
        var wholePath = Assert.Single(entries, entry => entry.Name == "whole-path.dat");
        var lastSegment = Assert.Single(entries, entry => entry.Name == "last-segment.dat");
        Assert.Equal((folder.Id, CatalogDocumentType.File, 24L), (wholePath.ParentId, wholePath.Type, wholePath.Size));
        Assert.Equal((folder.Id, CatalogDocumentType.File, 48L),
            (lastSegment.ParentId, lastSegment.Type, lastSegment.Size));
    }
#endif

    [Fact]
    public async Task NewCatalog_ClearsTheWorkingCopy_AndSavesOnlyNewEntries()
    {
        using var workspace = new TestWorkspace();
        var originalPath = workspace.GetPath("original.ascd");
        var formats = new FileFormatManager([LegacyAscdReaderFixture.CreateReader()]);
        await new CatalogSaveService(formats).SaveAsync(originalPath,
            [new CatalogDocument { Id = "original", Name = "Original disk", Type = CatalogDocumentType.Media }],
            [], _ => Task.FromResult(true));
        var originalBytes = await File.ReadAllBytesAsync(originalPath);
        var loader = new CatalogLoadService(formats);
        var original = await loader.LoadAsync(originalPath,
            (payload, _) => CatalogImportTests.Extract(payload!), new RecordingProgress());

        var databaseDirectory = workspace.Root;
        var databaseManager = new DatabaseManager();
        global::Couchbase.Lite.Database? database = null;
        try
        {
            database = databaseManager.Connect("default", databaseDirectory);
            var repositories = new RepositoryManager(databaseManager);
            var repository = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
            foreach (var entry in original)
            {
                repository.Save(entry.Id, entry);
            }

            using var newCatalog = MainWindowViewModel.CreateNewCatalog(repositories);

            Assert.Empty(repository.GetAll());
            Assert.Empty(newCatalog.TreeNodes);
            Assert.Empty(newCatalog.BrowserItems);
            Assert.Empty(newCatalog.GetAllCatalogEntries());
            Assert.Null(newCatalog.SelectedTreeNode);
            Assert.Null(newCatalog.SelectedBrowserItem);
            Assert.Null(newCatalog.CurrentCatalogPath);
            Assert.False(newCatalog.IsDirtyDocument);

            var newPath = workspace.GetPath("new-catalog.ascd");
            var added = newCatalog.AddTitleOnlyMedia("New disk", parentId: null);
            await new CatalogSaveService(formats).SaveAsync(newPath, newCatalog.GetAllCatalogEntries(), [],
                _ => Task.FromResult(true));
            newCatalog.CompleteSaveCatalog(newPath);
            var saved = await loader.LoadAsync(newPath, (payload, _) => CatalogImportTests.Extract(payload!),
                new RecordingProgress());
            Assert.Equal(added.Id, Assert.Single(saved).Id);
            Assert.False(newCatalog.IsDirtyDocument);

            var reopened = await loader.LoadAsync(originalPath,
                (payload, _) => CatalogImportTests.Extract(payload!), new RecordingProgress());
            Assert.Equal(original.Select(entry => entry.Id), reopened.Select(entry => entry.Id));
            Assert.Equal(originalBytes, await File.ReadAllBytesAsync(originalPath));
        }
        finally
        {
            database?.Dispose();
            databaseManager.Dispose();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CreateNewCatalog_ClearsEntriesAndCollectionsButKeepsOptions(bool hasEntries)
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        using var database = databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var entries = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        var collections = Assert.IsType<VirtualCollectionDocumentRepository>(
            repositories.For<VirtualCollectionDocument>());
        var tags = Assert.IsType<TagDocumentRepository>(repositories.For<TagDocument>());
        var options = Assert.IsType<AppOptionsDocumentRepository>(repositories.For<AppOptionsDocument>());
        if (hasEntries)
        {
            entries.Save("root", new CatalogDocument
            {
                Id = "root",
                Name = "Root",
                Type = CatalogDocumentType.Folder
            });
            entries.Save("child", new CatalogDocument
            {
                Id = "child",
                ParentId = "root",
                Name = "File",
                Type = CatalogDocumentType.File
            });
        }

        collections.Save("manual", new VirtualCollectionDocument
        {
            Id = "manual",
            Name = "Previous manual collection",
            EntryIds = hasEntries ? ["child"] : []
        });
        collections.Save("dynamic", new VirtualCollectionDocument
        {
            Id = "dynamic",
            Name = "Previous saved search",
            Kind = VirtualCollectionKind.Dynamic
        });
        tags.Save("tag-previous-name", new TagDocument { Id = "tag-previous-name", Name = "Previous tag" });
        var appOptions = options.GetOrCreateAppOptions();
        appOptions.PluginPath = Path.Combine(workspace.Root, "custom-plugins");
        options.Save(AppOptionsDocument.DocumentId, appOptions);

        using var catalog = MainWindowViewModel.CreateNewCatalog(repositories);

        Assert.Same(database, entries.Collection.Database);
        Assert.Empty(entries.GetAll());
        Assert.Empty(catalog.GetAllCatalogEntries());
        Assert.Empty(collections.GetOrdered());
        Assert.Empty(tags.GetOrdered());
        Assert.Equal("Previous tag", tags.CreateTag("Previous tag").Name);
        Assert.Equal(appOptions.PluginPath, options.GetOrCreateAppOptions().PluginPath);
        var collectionsPage = catalog.CreateOptionsRequest(preselectCategoryId: null).Dialog.CollectionsPage;
        Assert.Empty(Assert.IsType<CollectionsDialogViewModel>(collectionsPage).Collections);
    }

    [Fact]
    public async Task FailedLoad_PropagatesErrorAndProgressStateCanBeCleared()
    {
        var vm = MainWindowViewModel.CreateForInMemoryCatalog([]);
        vm.IsStatusBarVisible = false;
        vm.BeginCatalogLoad();
        Assert.True(vm.IsStatusBarShown);
        Assert.True(vm.IsProgressVisible);
        Assert.False(vm.IsCatalogInteractionEnabled);
        vm.ReportCatalogLoadProgress(75);
        vm.ReportCatalogLoadProgress(20);
        Assert.Equal(75, vm.ProgressValue);
        try
        {
            var service = new CatalogLoadService(new FileFormatManager([LegacyAscdReaderFixture.CreateReader()]));
            await Assert.ThrowsAsync<FileNotFoundException>(() => service.LoadAsync(
                Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ascd"), (_, _) => 0, new RecordingProgress()));
            vm.StatusText = "Load failed";
        }
        finally
        {
            vm.EndCatalogLoad();
        }
        vm.ReportCatalogLoadProgress(100);
        Assert.Equal("Load failed", vm.StatusText);
        Assert.False(vm.IsProgressVisible);
        Assert.False(vm.IsStatusBarShown);
        Assert.False(vm.IsStatusBarVisible);
        Assert.True(vm.IsCatalogInteractionEnabled);
        Assert.Equal(0, vm.ProgressValue);
    }

    [Fact]
    public async Task FormatCatalogsExposeBackingFileNameToReadersAndWriters()
    {
        using var workspace = new TestWorkspace();
        var source = workspace.GetPath("media.json");
        await File.WriteAllTextAsync(source, "{}");
        var reader = new FileNameReader();
        var writer = new FileNameWriter();
        var formats = new FileFormatManager([reader, writer]);

        using var read = await formats.ReadCatalog(source, "file-name-reader");

        Assert.Equal("media.json", read.FileName);
        Assert.Equal("file-name-reader", read.FileFormatId);
        Assert.Equal("media.json", reader.SeenFileName);
        Assert.Equal("file-name-reader", reader.SeenFileFormatId);
        Assert.False(read.HasUnsavedChanges);
        var output = workspace.GetPath("saved.json");
        await formats.WriteCatalogAsync("file-name-writer", output, read);
        Assert.Equal("media.json", writer.WriteFileName);
        Assert.Equal("file-name-reader", writer.WriteFileFormatId);
        await formats.AssessDataLossAsync("file-name-writer", Path.GetFileName(output), read, [],
            CancellationToken.None);
        Assert.Equal("media.json", writer.AssessFileName);
        Assert.Equal("file-name-reader", writer.AssessFileFormatId);

        using var named = new CatalogItemCollection([], fileName: "export.json", fileFormatId: "export-format");
        Assert.Equal("export.json", named.FileName);
        Assert.Equal("export-format", named.FileFormatId);
        Assert.False(named.HasUnsavedChanges);
    }

    private sealed class RecordingProgress : IProgress<int>
    {
        public ConcurrentQueue<int> Values { get; } = new();
        public void Report(int value) => Values.Enqueue(value);
    }

    private sealed class FileNameReader : IFileReader
    {
        public string? SeenFileName { get; private set; }
        public string? SeenFileFormatId { get; private set; }
        public FileFormatDescriptor SupportedFormat => new("file-name-reader", "File name reader", [".json"], [], true, false);

        public Task ReadAsync(string sourcePath, ICatalog catalog, CancellationToken cancellationToken = default)
        {
            SeenFileName = catalog.FileName;
            SeenFileFormatId = catalog.FileFormatId;
            return Task.CompletedTask;
        }
    }

    private sealed class FileNameWriter : IFileWriter
    {
        public FileFormatDescriptor SupportedFormat => new("file-name-writer", "File name writer", [".json"], [], false, true);
        public string? AssessFileName { get; private set; }
        public string? AssessFileFormatId { get; private set; }
        public string? WriteFileName { get; private set; }
        public string? WriteFileFormatId { get; private set; }

        public Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
            ICatalog catalog, CancellationToken cancellationToken = default)
        {
            AssessFileName = catalog.FileName;
            AssessFileFormatId = catalog.FileFormatId;
            return Task.FromResult<IReadOnlyList<FileFormatDataLossItem>>([]);
        }

        public Task<long> WriteAsync(string destinationPath, ICatalog catalog,
            CancellationToken cancellationToken = default)
        {
            WriteFileName = catalog.FileName;
            WriteFileFormatId = catalog.FileFormatId;
            return Task.FromResult(0L);
        }
    }

    private sealed class BlockingReader(ManualResetEventSlim release) : IFileReader
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Stream? Source { get; private set; }
        public FileFormatDescriptor SupportedFormat => new("blocking", "Blocking reader", [".tmp"], [], true, false);

        public async Task ReadAsync(string sourcePath, ICatalog catalog, CancellationToken cancellationToken)
        {
            await using var source = File.OpenRead(sourcePath);
            Source = source;
            Entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10), cancellationToken)) throw new TimeoutException();
            await catalog.Items.ReplaceAsync(ReadRecordsAsync(), cancellationToken).ConfigureAwait(false);
        }

        private static async IAsyncEnumerable<CatalogItem> ReadRecordsAsync()
        {
            await Task.Yield();
            yield return new CatalogItem("one", "catalog", CatalogItemKind.File);
        }
    }
}

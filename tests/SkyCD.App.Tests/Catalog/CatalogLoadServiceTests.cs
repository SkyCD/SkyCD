using SkyCD.Core.Catalog.FileFormats;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using static SkyCD.App.Tests.DataLossFixture;
using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.Presentation.Catalog;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;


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





    [Fact]
    public async Task NewCatalog_ClearsTheWorkingCopy_AndSavesOnlyNewEntries()
    {
        using var workspace = new TestWorkspace();
        var originalPath = workspace.GetPath("original.ascd");
        var formats = new FileFormatManager([LegacyAscdReaderFixture.CreateReader()]);
        await new CatalogSaveService(formats).SaveAsync(originalPath,
            [new CatalogDocument { Id = "original", Name = "Original disk", Type = CatalogDocumentType.Media }],
            new FileFormatDataLossCollection(), _ => Task.FromResult(true));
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
            await new CatalogSaveService(formats).SaveAsync(newPath, newCatalog.GetAllCatalogEntries(), new FileFormatDataLossCollection(),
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
    public void CreateNewCatalog_ClearsEntriesAndCatalogPropertiesButKeepsOptions(bool hasEntries)
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        using var database = databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var entries = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        var properties = (CatalogPropertiesDocumentRepository)repositories.For<CatalogPropertiesDocument>();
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

        properties.Replace(new SkyCD.Documents.Collections.PropertiesCollection { ["skycd.tag_definitions"] = "previous" });
        var appOptions = options.GetOrCreateAppOptions();
        appOptions.PluginPath = Path.Combine(workspace.Root, "custom-plugins");
        options.Save(AppOptionsDocument.DocumentId, appOptions);

        using var catalog = MainWindowViewModel.CreateNewCatalog(repositories);

        Assert.Same(database, entries.Collection.Database);
        Assert.Empty(entries.GetAll());
        Assert.Empty(catalog.GetAllCatalogEntries());
        Assert.Empty(properties.ReadProperties());
        Assert.Equal(appOptions.PluginPath, options.GetOrCreateAppOptions().PluginPath);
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
        await formats.AssessDataLossAsync("file-name-writer", Path.GetFileName(output), read, new FileFormatDataLossCollection(),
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

    private sealed class FileNameReader : IFileReaderCapability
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

    private sealed class FileNameWriter : IFileWriterCapability
    {
        public FileFormatDescriptor SupportedFormat => new("file-name-writer", "File name writer", [".json"], [], false, true);
        public string? AssessFileName { get; private set; }
        public string? AssessFileFormatId { get; private set; }
        public string? WriteFileName { get; private set; }
        public string? WriteFileFormatId { get; private set; }

        public Task<FileFormatDataLossCollection> AssessDataLossAsync(string fileName,
            ICatalog catalog, CancellationToken cancellationToken = default)
        {
            AssessFileName = catalog.FileName;
            AssessFileFormatId = catalog.FileFormatId;
            return Task.FromResult(new FileFormatDataLossCollection());
        }

        public Task<long> WriteAsync(string destinationPath, ICatalog catalog,
            CancellationToken cancellationToken = default)
        {
            WriteFileName = catalog.FileName;
            WriteFileFormatId = catalog.FileFormatId;
            return Task.FromResult(0L);
        }
    }

    private sealed class BlockingReader(ManualResetEventSlim release) : IFileReaderCapability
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

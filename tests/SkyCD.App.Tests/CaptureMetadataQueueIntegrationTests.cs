using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite;
using DryIoc;
using SkyCD.Couchbase;
using SkyCD.Couchbase.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Sources;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.TestSupport;
using SkyCD.UI.Capture;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Covers the capture import path (#1191): frames land under the capture folder the plugin reports and every
/// imported entry gets a durable metadata-queue marker, so extraction survives a restart and never runs twice
/// for the same entry.
/// </summary>
public sealed class CaptureMetadataQueueIntegrationTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();

    public void Dispose() => sandbox.Dispose();

    [Fact]
    public void Enqueue_KeepsOneMarkerPerEntryId()
    {
        using var context = new TestContext();
        var first = DateTimeOffset.UtcNow;

        context.Queue.Enqueue("entry-1", first);
        context.Queue.Enqueue("entry-1", first.AddMinutes(5));

        var pending = Assert.Single(context.Queue.GetPending());
        Assert.Equal("entry-1", pending.EntryId);
        Assert.Equal(first, pending.EnqueuedAtUtc);
        Assert.Equal(0, pending.Attempts);
    }

    [Fact]
    public void Pending_DrainsOldestFirst()
    {
        using var context = new TestContext();
        var earliest = DateTimeOffset.UtcNow.AddMinutes(-3);
        context.Queue.Enqueue("entry-new", earliest.AddMinutes(2));
        context.Queue.Enqueue("entry-old", earliest);
        context.Queue.Enqueue("entry-mid", earliest.AddMinutes(1));

        Assert.Equal(
            ["entry-old", "entry-mid", "entry-new"],
            context.Queue.GetPending().Select(item => item.EntryId));
    }

    [Fact]
    public void RecordAttempt_CountsRetriesAndRemoveClearsTheMarker()
    {
        using var context = new TestContext();
        context.Queue.Enqueue("entry-1", DateTimeOffset.UtcNow);

        context.Queue.RecordAttempt("entry-1");
        context.Queue.RecordAttempt("entry-1");
        Assert.Equal(2, Assert.Single(context.Queue.GetPending()).Attempts);

        context.Queue.Remove("entry-1");
        Assert.Empty(context.Queue.GetPending());
        Assert.False(context.Queue.HasPending());
    }

    [Fact]
    public void Queue_SurvivesAReopenedRepository()
    {
        using var context = new TestContext();
        context.Queue.Enqueue("entry-1", DateTimeOffset.UtcNow);

        var reopened = (CaptureMetadataQueueRepository)context.Repositories.For<CaptureMetadataQueueDocument>();

        Assert.Equal("entry-1", Assert.Single(reopened.GetPending()).EntryId);
    }

    [Fact]
    public async Task Import_WritesEntriesUnderTheCaptureFolderAndQueuesMetadata()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        viewModel.CurrentCatalogPath = Path.Combine(context.MediaDirectory, "captures.scd");

        await viewModel.ImportSourceFilesAsync([BuildCapturedFile(context)]);

        var catalog = context.Catalog.GetAll();
        var capture = Assert.Single(catalog, entry =>
            entry.Name == "frame-1.jpg" && entry.Type == CatalogDocumentType.File);
        var dateFolder = catalog.Single(entry => entry.Id == capture.ParentId);
        var motion = catalog.Single(entry => entry.Id == dateFolder.ParentId);
        Assert.Equal("Motion", motion.Name);
        Assert.Equal("library", motion.ParentId);
        Assert.Equal(capture.Size, dateFolder.Size);
        Assert.Equal(capture.Size, motion.Size);
        Assert.Equal(
            Path.Combine(context.MediaDirectory, "frame-1.jpg"),
            capture.Properties[MediaSourcePathPropertyKey]);

        Assert.Equal(capture.Id, Assert.Single(context.Queue.GetPending()).EntryId);
    }

    [Fact]
    public async Task CaptureFolder_ExistsBeforeMotionAndCollectsFramesUnderTheSelectedFolder()
    {
        using var context = new TestContext();
        context.Catalog.Save("selected", new CatalogDocument
        {
            Id = "selected",
            ParentId = "library",
            Name = "Selected collection",
            Type = CatalogDocumentType.Folder
        });
        using var viewModel = context.CreateViewModel();
        viewModel.CurrentCatalogPath = Path.Combine(context.MediaDirectory, "captures.scd");

        await viewModel.EnsureCaptureFolderAsync("Front door", "selected", "front-door-source");
        var folder = Assert.Single(context.Catalog.GetChildrenOf("selected"));
        Assert.Equal("Front door", folder.Name);
        Assert.Equal(CatalogDocument.CaptureFolderIconGlyph, folder.IconGlyph);
        Assert.Empty(context.Catalog.GetChildrenOf(folder.Id));

        var file = BuildCapturedFile(context);
        var properties = new Dictionary<string, string>(file.Properties)
        {
            [ICaptureCatalogPlacement.ParentIdProperty] = "selected",
            [ICaptureCatalogPlacement.SourceIdProperty] = "front-door-source"
        };
        await viewModel.ImportSourceFilesAsync([file with { Folder = "Front door", Properties = properties }]);
        await viewModel.EnsureCaptureFolderAsync("Front door", "selected");

        Assert.Equal(folder.Id, Assert.Single(context.Catalog.GetChildrenOf("selected")).Id);
        var date = Assert.Single(context.Catalog.GetChildrenOf(folder.Id));
        Assert.Equal("folder", date.IconGlyph);
        var frame = Assert.Single(context.Catalog.GetChildrenOf(date.Id));
        Assert.Equal(file.Name, frame.Name);
        Assert.False(frame.Properties.ContainsKey(ICaptureCatalogPlacement.ParentIdProperty));

        var items = viewModel.BrowserItems;
        await viewModel.ImportSourceFilesAsync([file with { Folder = "Front door", Name = "frame-2.jpg", Properties = properties }]);
        Assert.Same(items, viewModel.BrowserItems);

        viewModel.ToggleCapturePausedCommand.Execute(folder.Id);
        Assert.True(viewModel.IsCapturePaused("front-door-source", "Previously named folder", "selected"));
        Assert.True(viewModel.IsDirtyDocument);
        using var reopened = context.CreateViewModel();
        Assert.True(reopened.IsCapturePaused("front-door-source", "Front door", "selected"));
        reopened.ToggleCapturePausedCommand.Execute(folder.Id);
        Assert.False(reopened.IsCapturePaused("front-door-source", "Front door", "selected"));
    }

    [Fact]
    public async Task SourceFactoryOutput_RenamesTemporaryCatalogEntryInPlace()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        viewModel.CurrentCatalogPath = Path.Combine(context.MediaDirectory, "captures.scd");
        var file = BuildCapturedFile(context);
        var temporaryPath = Path.ChangeExtension(file.Properties["FullName"], ".tmp");
        var temporaryProperties = new Dictionary<string, string>(file.Properties)
        {
            ["FullName"] = temporaryPath,
            [ICaptureCatalogPlacement.TemporaryPathProperty] = temporaryPath
        };
        await viewModel.ImportSourceFilesAsync([file with
        {
            Name = Path.GetFileName(temporaryPath), Size = 0, Properties = temporaryProperties
        }]);
        var temporary = Assert.Single(context.Catalog.GetAll(), entry => entry.Type == CatalogDocumentType.File);
        Assert.EndsWith(".tmp", temporary.Name);
        Assert.Empty(context.Queue.GetPending());

        var finalProperties = new Dictionary<string, string>(file.Properties)
        {
            [ICaptureCatalogPlacement.TemporaryPathProperty] = temporaryPath
        };
        await viewModel.ImportSourceFilesAsync([file with { Properties = finalProperties }]);

        var finalized = Assert.Single(context.Catalog.GetAll(), entry => entry.Type == CatalogDocumentType.File);
        Assert.Equal(temporary.Id, finalized.Id);
        Assert.Equal(file.Name, finalized.Name);
        Assert.Equal(file.Size, finalized.Size);
        Assert.Equal(finalized.Id, Assert.Single(context.Queue.GetPending()).EntryId);
    }

    [Fact]
    public async Task CaptureRetention_RemovesTheExpiredEntryAndUpdatesFolderSize()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        viewModel.CurrentCatalogPath = Path.Combine(context.MediaDirectory, "captures.scd");
        var file = BuildCapturedFile(context);
        var expiredPath = Path.Combine(context.MediaDirectory, file.Date, file.Name);
        var properties = new Dictionary<string, string>(file.Properties)
        {
            ["FullName"] = expiredPath,
            [ICaptureCatalogPlacement.SourceIdProperty] = "capture-1"
        };
        await viewModel.ImportSourceFilesAsync([file with { Properties = properties }]);
        Assert.Contains(context.Catalog.GetAll(), entry => entry.Name == file.Name);

        var host = new SourceFactoryHostApi(() => viewModel);
        await host.RemoveExpiredCaptureAsync("capture-1", file.Folder, null, expiredPath, CancellationToken.None);

        var captureFolder = Assert.Single(context.Catalog.GetChildrenOf("library"));
        var day = Assert.Single(context.Catalog.GetChildrenOf(captureFolder.Id));
        Assert.Empty(context.Catalog.GetChildrenOf(day.Id));
        Assert.Equal(0, day.Size);
        Assert.Equal(0, captureFolder.Size);
    }

    [Fact]
    public async Task Capture_CreatesAFolderAndImportsInANewUnsavedCatalog()
    {
        using var context = new TestContext();
        using var viewModel = MainWindowViewModel.CreateNewCatalog(context.Repositories);
        Assert.Null(viewModel.CurrentCatalogPath);
        Assert.True(viewModel.IsCaptureCatalogOpen);
        Assert.Empty(context.Catalog.GetAll());

        await viewModel.EnsureCaptureFolderAsync("Motion", DropDestination.LibraryRootId);
        var folder = Assert.Single(context.Catalog.GetChildrenOf(DropDestination.LibraryRootId));
        Assert.Equal("Motion", folder.Name);

        await viewModel.ImportSourceFilesAsync([BuildCapturedFile(context)]);

        Assert.Equal(folder.Id, Assert.Single(context.Catalog.GetChildrenOf(DropDestination.LibraryRootId)).Id);
        var date = Assert.Single(context.Catalog.GetChildrenOf(folder.Id));
        Assert.Equal("frame-1.jpg", Assert.Single(context.Catalog.GetChildrenOf(date.Id)).Name);
        Assert.True(viewModel.IsDirtyDocument);
        Assert.Null(viewModel.CurrentCatalogPath);
    }

    [Fact]
    public async Task Import_WhileCatalogIsLoading_ThrowsInsteadOfWriting()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        viewModel.BeginCatalogLoad();

        await Assert.ThrowsAsync<MotionCaptureCatalogUnavailableException>(
            () => viewModel.ImportSourceFilesAsync([BuildCapturedFile(context)]));

        Assert.False(viewModel.IsCaptureCatalogOpen);
        Assert.Empty(context.Queue.GetPending());
    }

    private const string MediaSourcePathPropertyKey = "FullName";

    private static SourceFile BuildCapturedFile(TestContext context)
    {
        var path = Path.Combine(context.MediaDirectory, "frame-1.jpg");
        if (!File.Exists(path))
        {
            File.WriteAllBytes(path, new byte[64]);
        }

        var info = new FileInfo(path);
        return new SourceFile(
            "Motion",
            info.LastWriteTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            info.Name,
            info.Length,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Name"] = info.Name,
                ["FullName"] = info.FullName,
                ["LastWriteTime"] = info.LastWriteTime.ToString("O", CultureInfo.InvariantCulture)
            });
    }

    private sealed class TestContext : IDisposable
    {
        private readonly Container container = new();
        private readonly TestWorkspace workspace = new();

        public TestContext()
        {
            new CouchbaseServiceRegistrator().RegisterServices(container);
            Repositories = container.Resolve<RepositoryManager>();
            Catalog = (CatalogDocumentRepository)Repositories.For<CatalogDocument>();
            Queue = (CaptureMetadataQueueRepository)Repositories.For<CaptureMetadataQueueDocument>();
            Catalog.Save("library", new CatalogDocument
            {
                Id = "library",
                Name = "Library",
                Type = CatalogDocumentType.Folder
            });

            MediaDirectory = workspace.Root;
        }

        public RepositoryManager Repositories { get; }

        public CatalogDocumentRepository Catalog { get; }

        public CaptureMetadataQueueRepository Queue { get; }

        public string MediaDirectory { get; }

        public MainWindowViewModel CreateViewModel() => new(Repositories);

        public void Dispose()
        {
            try
            {
                container.Resolve<DatabaseManager>().GetDatabase().Close();
            }
            catch (Exception exception) when (exception is CouchbaseException or InvalidOperationException)
            {
                // Already closed by the test.
            }

            container.Dispose();
            workspace.Dispose();
        }
    }
}

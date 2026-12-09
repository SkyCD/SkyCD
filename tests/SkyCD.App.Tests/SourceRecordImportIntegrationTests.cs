using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Exceptions;
using SkyCD.Presentation.Sources;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.Presentation.Scanning;
using SkyCD.TestFixtures;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class SourceRecordImportIntegrationTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();

    public void Dispose() => sandbox.Dispose();

    [Fact]
    public async Task CreatingLiveSourceFolderPersistsSettingsAndRegistersOnlyAfterValidation()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var failures = new List<Exception>();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => failures.Add(exception));
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];
        var settings = new Dictionary<string, string?> { ["filter"] = "documents" };
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.CreateSourceFolderAsync(source, context.CatalogPath,
            "library", "Feed", "test.feed", settings, null, sources, cancellation.Token));
        await Assert.ThrowsAsync<SourceRecordImportException>(() => host.CreateSourceFolderAsync(source, context.CatalogPath,
            "missing", "Feed", "test.feed", settings, null, sources, CancellationToken.None));
        await Assert.ThrowsAsync<SourceRecordImportException>(() => host.CreateSourceFolderAsync(new TestLiveSource(),
            context.CatalogPath, "library", "Feed", "test.feed", settings, null, sources, CancellationToken.None));
        Assert.Empty(context.Catalog.GetChildrenOf("library"));
        Assert.Empty(source.Tokens);

        await host.CreateSourceFolderAsync(source, context.CatalogPath, "library", "Feed", "test.feed", settings,
            null, sources, CancellationToken.None);

        var folder = Assert.Single(context.Catalog.GetChildrenOf("library"));
        Assert.Equal(folder.Id, source.LastFolder?.Id);
        Assert.Equal("test.feed", source.LastFolder?.SourceType);
        Assert.Equal("documents", source.LastFolder?.Properties["filter"]);
        var token = Assert.Single(source.Tokens);

        context.Catalog.Delete(folder.Id);
        context.Catalog.InvalidateSnapshot();
        await host.SynchronizeAsync(sources);
        Assert.Same(token, Assert.Single(source.Revoked));

        context.Catalog.Save(folder.Id, folder);
        await host.SynchronizeAsync(sources);
        Assert.Equal(2, source.Tokens.Count);
        Assert.NotSame(token, source.Tokens[1]);

        state.Attach(null);
        await host.SynchronizeAsync(sources);
        Assert.Equal(source.Tokens, source.Revoked);
        Assert.Empty(failures);
    }

    [Fact]
    public async Task PausedCaptureFolderRejectsWritesAndResumesWithANewToken()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];
        await host.CreateSourceFolderAsync(source, context.CatalogPath, "library", "Front door", "test.feed",
            new Dictionary<string, string?>(), context.MediaDirectory, sources, CancellationToken.None);
        var folder = Assert.Single(context.Catalog.GetChildrenOf("library"));
        var first = Assert.Single(source.Tokens);
        var service = host.ForPlugin("skycd.test");
        var physicalDirectory = Directory.CreateDirectory(Path.Combine(context.MediaDirectory, "2026-12-09"));
        var physicalPath = Path.Combine(physicalDirectory.FullName, "Frame.jpg");
        await File.WriteAllBytesAsync(physicalPath, [1, 2, 3]);
        var record = new CatalogRecord("frame", "Frame.jpg", CatalogRecordKind.File) { SourceFilePath = physicalPath };

        viewModel.ToggleCapturePausedCommand.Execute(folder.Id);
        await Assert.ThrowsAsync<InvalidCatalogMediaTokenException>(() => service.UpsertAsync(first, record));
        await host.SynchronizeAsync(sources);
        Assert.Same(first, Assert.Single(source.Revoked));

        viewModel.ToggleCapturePausedCommand.Execute(folder.Id);
        await host.SynchronizeAsync(sources);
        var second = source.Tokens[1];
        await service.UpsertAsync(second, record);
        var dateFolder = Assert.Single(context.Catalog.GetChildrenOf(folder.Id));
        Assert.Equal("2026-12-09", dateFolder.Name);
        var frame = Assert.Single(context.Catalog.GetChildrenOf(dateFolder.Id));
        Assert.Equal("Frame.jpg", frame.Name);
        Assert.Equal(3, frame.Size);
        Assert.Equal(physicalPath, frame.Properties["FullName"]);

        await service.UpsertAsync(second, record);
        Assert.Equal(frame.Id, Assert.Single(context.Catalog.GetChildrenOf(dateFolder.Id)).Id);
        await service.DeleteAsync(second, record.Id);
        Assert.Empty(context.Catalog.GetChildrenOf(dateFolder.Id));
        Assert.Equal(0, context.Catalog.Get(folder.Id)!.Size);
    }

    [Fact]
    public async Task RebindingTheDestinationRevokesTheOldScopeAndLimitsWritesToTheNewDirectory()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];
        var destination = Directory.CreateDirectory(Path.Combine(context.MediaDirectory, "new")).FullName;
        var settings = new Dictionary<string, string?>();
        await host.CreateSourceFolderAsync(source, context.CatalogPath, "library", "Capture", "test.feed",
            settings, context.MediaDirectory, sources, CancellationToken.None);
        var folder = source.LastFolder!;
        var oldToken = Assert.Single(source.Tokens);
        var oldPath = Path.Combine(context.MediaDirectory, "previous.jpg");
        var newPath = Path.Combine(destination, "current.jpg");
        await File.WriteAllBytesAsync(oldPath, [1]);
        await File.WriteAllBytesAsync(newPath, [2]);
        var oldRecord = new CatalogRecord("old", "previous.jpg", CatalogRecordKind.File) { SourceFilePath = oldPath };
        var newRecord = new CatalogRecord("new", "current.jpg", CatalogRecordKind.File) { SourceFilePath = newPath };
        var catalog = host.ForPlugin("skycd.test");
        await catalog.UpsertAsync(oldToken, oldRecord);

        await Assert.ThrowsAsync<SourceRecordImportException>(() =>
            viewModel.ChangeLiveSourceDestinationAsync(folder.Id, destination, state.Generation - 1, CancellationToken.None));
        Assert.Single(source.Tokens);

        await viewModel.ChangeLiveSourceDestinationAsync(folder.Id, destination, state.Generation, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidCatalogMediaTokenException>(() => catalog.UpsertAsync(oldToken, newRecord));
        await host.SynchronizeAsync(sources);

        Assert.Same(oldToken, Assert.Single(source.Revoked));
        var newToken = source.Tokens[1];
        Assert.Equal(destination, source.LastFolder!.Properties[MainWindowViewModel.LiveSourceRoot]);
        await Assert.ThrowsAsync<SourceRecordImportException>(() => catalog.UpsertAsync(newToken, oldRecord));
        await catalog.UpsertAsync(newToken, newRecord);
        Assert.Equal(new[] { "current.jpg", "previous.jpg" },
            context.Catalog.GetChildrenOf(folder.Id).Select(entry => entry.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task LiveSourceVirtualPathsStayBelowTheRegisteredFolder()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];
        await host.CreateSourceFolderAsync(source, context.CatalogPath, "library", "Feed", "test.feed",
            new Dictionary<string, string?>(), null, sources, CancellationToken.None);
        var token = Assert.Single(source.Tokens);
        var service = host.ForPlugin("skycd.test");
        var record = new CatalogRecord("asset", "file.txt", CatalogRecordKind.File) { Path = "remote/files/file.txt" };

        await Assert.ThrowsAsync<SourceRecordImportException>(() =>
            service.UpsertAsync(token, record with { Path = "../file.txt" }));
        await Assert.ThrowsAsync<SourceRecordImportException>(() =>
            service.UpsertAsync(token, record with { Path = "remote/files/other.txt" }));
        Assert.Empty(context.Catalog.GetChildrenOf(source.LastFolder!.Id));

        await service.UpsertAsync(token, record);
        var remote = Assert.Single(context.Catalog.GetChildrenOf(source.LastFolder.Id));
        var files = Assert.Single(context.Catalog.GetChildrenOf(remote.Id));
        Assert.Equal("files", files.Name);
        Assert.Equal("file.txt", Assert.Single(context.Catalog.GetChildrenOf(files.Id)).Name);
        await service.DeleteAsync(token, "asset");
        Assert.Empty(context.Catalog.GetChildrenOf(files.Id));
    }

    [Fact]
    public async Task LiveTransferUsesTheRegisteredSourceAndRejectsCrossFolderAndStaleRecords()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestFileLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];
        var settings = new Dictionary<string, string?>();

        await host.CreateSourceFolderAsync(source, context.CatalogPath, "library", "First", "test.feed",
            settings, null, sources, CancellationToken.None);
        var first = source.LastFolder!;
        var firstToken = Assert.Single(source.Tokens);
        await host.CreateSourceFolderAsync(source, context.CatalogPath, "library", "Second", "test.feed",
            settings, null, sources, CancellationToken.None);
        var second = source.LastFolder!;
        var transferPath = $"/{first.Id}/reports/asset.txt";
        await host.ForPlugin("skycd.test").UpsertAsync(firstToken,
            new CatalogRecord(transferPath, "asset.txt", CatalogRecordKind.File) { Path = "reports/asset.txt" });
        var directory = Assert.Single(context.Catalog.GetChildrenOf(first.Id));
        var entry = Assert.Single(context.Catalog.GetChildrenOf(directory.Id));
        var download = Assert.IsType<InternetSourceFile>(viewModel.GetInternetSourceFile(entry.Id));
        Assert.True(download.CanDrop);
        using var stream = new MemoryStream();

        await host.CopyLiveSourceFileAsync(download, stream, CancellationToken.None);

        Assert.Equal(transferPath, source.CopiedPath);
        Assert.Equal([42], stream.ToArray());
        var wrongFolder = Assert.IsType<CatalogDocument>(context.Catalog.Get(second.Id));
        await Assert.ThrowsAsync<InvalidCatalogMediaTokenException>(() =>
            host.CopyLiveSourceFileAsync(download with { Source = wrongFolder }, stream, CancellationToken.None));

        state.Attach(null);
        await Assert.ThrowsAsync<InvalidCatalogMediaTokenException>(() =>
            host.CopyLiveSourceFileAsync(download, stream, CancellationToken.None));
    }

    [Fact]
    public async Task ScheduledSyncReregistersOnlyOptedInFoldersAndHonorsTheInterval()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];

        await host.CreateSourceFolderAsync(source, context.CatalogPath, "library", "Default", "test.feed",
            new Dictionary<string, string?>(), null, sources, CancellationToken.None);
        var defaultToken = Assert.Single(source.Tokens);
        await host.CreateSourceFolderAsync(source, context.CatalogPath, "library", "Opted in", "test.feed",
            new Dictionary<string, string?> { [CatalogServiceHost.AutomaticSyncProperty] = "True" }, null, sources,
            CancellationToken.None);
        var optedInToken = source.Tokens[1];

        await host.RefreshDueSourcesAsync(sources, DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Empty(source.Revoked);
        var due = DateTimeOffset.UtcNow.AddHours(2);
        await host.RefreshDueSourcesAsync(sources, due, CancellationToken.None);
        Assert.Same(optedInToken, Assert.Single(source.Revoked));
        Assert.DoesNotContain(defaultToken, source.Revoked);
        Assert.Equal("Opted in", source.LastFolder?.Name);
        Assert.Equal(3, source.Tokens.Count);

        await host.RefreshDueSourcesAsync(sources, due.AddSeconds(15), CancellationToken.None);
        Assert.Equal(3, source.Tokens.Count);
    }

    [Fact]
    public async Task LiveSourceCanUpdateProtectedStateOnItsOwnFolderWithoutChangingPlacement()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];
        var previousPassword = CatalogPropertyProtection.CatalogPassword;
        try
        {
            CatalogPropertyProtection.CatalogPassword = "test-live-folder-password";
            await host.CreateSourceFolderAsync(source, context.CatalogPath, "library", "Inbox", "test.feed",
                new Dictionary<string, string?>(), null, sources, CancellationToken.None);
            var folder = source.LastFolder!;
            var service = host.ForPlugin("skycd.test");
            var token = Assert.Single(source.Tokens);
            var change = folder with
            {
                Name = "Different title",
                ParentId = null,
                Properties = new Dictionary<string, object?>
                {
                    ["skycd.test_state"] = "reviewed",
                    ["skycd.test_credentials"] = "private state"
                }
            };
            await Assert.ThrowsAsync<SourceRecordImportException>(() =>
                service.UpsertAsync(token, change with { Id = "library" }));
            await Assert.ThrowsAsync<SourceRecordImportException>(() =>
                service.UpsertAsync(token, change with
                {
                    Properties = new Dictionary<string, object?> { ["skycd.live_source_type"] = "different" }
                }));

            await service.UpsertAsync(token, change);
            var saved = context.Catalog.Get(folder.Id)!;
            Assert.Equal("Inbox", saved.Name);
            Assert.Equal("library", saved.ParentId);
            Assert.Equal("reviewed", saved.Properties["skycd.test_state"]);
            Assert.True(CatalogPropertyProtection.IsEncrypted(saved.Properties["skycd.test_credentials"]));
            Assert.Empty(context.Queue.GetPending());

            await service.UpsertAsync(token, change with
            {
                Properties = new Dictionary<string, object?> { ["skycd.test_state"] = null }
            });
            Assert.False(context.Catalog.Get(folder.Id)!.Properties.ContainsKey("skycd.test_state"));
        }
        finally
        {
            CatalogPropertyProtection.CatalogPassword = previousPassword;
        }
    }

    [Fact]
    public async Task LiveSourceUpsertProtectsDeclaredSecretsBeforeTheyReachSnapshots()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        var service = host.ForPlugin("skycd.test");
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];
        var previousPassword = CatalogPropertyProtection.CatalogPassword;
        try
        {
            CatalogPropertyProtection.CatalogPassword = "test-live-source-password";
            await host.CreateSourceFolderAsync(source, context.CatalogPath, "library", "Feed", "test.feed",
                new Dictionary<string, string?> { ["live_secret"] = "source credentials" }, null, sources, CancellationToken.None);
            Assert.Equal("source credentials", source.LastFolder?.Properties["live_secret"]);
            Assert.True(CatalogPropertyProtection.IsEncrypted(context.Catalog.Get(source.LastFolder!.Id)!.Properties["live_secret"]));
            await service.UpsertAsync(Assert.Single(source.Tokens), new CatalogRecord("product", "Product", CatalogRecordKind.File)
            {
                Properties = new Dictionary<string, object?> { ["live_secret"] = "license key" }
            });

            var stored = Assert.Single(context.Catalog.GetChildrenOf(source.LastFolder!.Id));
            Assert.True(CatalogPropertyProtection.IsEncrypted(stored.Properties["live_secret"]));
            Assert.Equal("license key", CatalogPropertyProtection.Read("live_secret", stored.Properties["live_secret"]));
            var read = Assert.Single(await service.ReadDocumentsAsync().ToArrayAsync(), record => record.Id == stored.Id);
            Assert.False(read.Properties.ContainsKey("live_secret"));
        }
        finally
        {
            CatalogPropertyProtection.CatalogPassword = previousPassword;
        }
    }

    [Fact]
    public async Task LiveSourceReplacementRevokesOldTokenAndRegistersTheLoadedFolder()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var failures = new List<Exception>();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => failures.Add(exception));
        var service = host.ForPlugin("skycd.test");
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.ReplaceDocumentsAsync(AsyncEnumerable.Empty<CatalogRecord>()));

        var root = new CatalogRecord("library", "Library", CatalogRecordKind.Folder);
        var folder = new CatalogRecord("feed", "Feed", CatalogRecordKind.Folder)
        {
            ParentId = root.Id,
            SourceType = "test.feed"
        };
        await host.ReplaceDocumentsAsync(new[] { root, folder }.ToAsyncEnumerable(), sources, CancellationToken.None);
        var first = Assert.Single(source.Tokens);
        Assert.Equal(folder.Id, source.LastFolder?.Id);
        var snapshot = service.ReadDocumentsAsync();

        var entry = new CatalogRecord("one", "New record", CatalogRecordKind.File) { ParentId = root.Id };
        await Assert.ThrowsAsync<InvalidCatalogMediaTokenException>(async () =>
            await host.ForPlugin("skycd.other").UpsertAsync(first, entry));
        await service.UpsertAsync(first, entry);
        var inserted = Assert.Single(context.Catalog.GetChildrenOf(folder.Id));
        Assert.Equal(inserted.Id, Assert.Single(context.Queue.GetPending()).EntryId);
        context.Queue.Remove(inserted.Id);
        await service.UpsertAsync(first, entry with { Name = "Updated record" });
        Assert.Equal(inserted.Id, Assert.Single(context.Catalog.GetChildrenOf(folder.Id)).Id);
        Assert.Empty(context.Queue.GetPending());
        Assert.Equal(2, (await snapshot.ToArrayAsync()).Length);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            host.ReplaceDocumentsAsync(new[] { root }.ToAsyncEnumerable(), sources, cancelled.Token));
        Assert.Empty(source.Revoked);
        Assert.NotNull(context.Catalog.Get(inserted.Id));

        var orphan = folder with { ParentId = "missing" };
        await Assert.ThrowsAsync<InvalidCatalogRecordStreamException>(() =>
            host.ReplaceDocumentsAsync(new[] { root, orphan }.ToAsyncEnumerable(), sources, CancellationToken.None));
        Assert.Empty(source.Revoked);
        Assert.NotNull(context.Catalog.Get(inserted.Id));

        await host.ReplaceDocumentsAsync(new[] { root, folder }.ToAsyncEnumerable(), sources, CancellationToken.None);
        Assert.Same(first, Assert.Single(source.Revoked));
        Assert.Equal(2, source.Tokens.Count);
        Assert.Empty(context.Catalog.GetChildrenOf(folder.Id));
        await Assert.ThrowsAsync<InvalidCatalogMediaTokenException>(async () => await service.DeleteAsync(first, entry.Id));

        var options = (AppOptionsDocumentRepository)context.Repositories.For<AppOptionsDocument>();
        var preferences = options.GetOrCreateAppOptions();
        preferences.IncludeMetadata = false;
        options.Save(AppOptionsDocument.DocumentId, preferences);
        await service.UpsertAsync(source.Tokens[1], entry);
        Assert.Empty(context.Queue.GetPending());
        await service.DeleteAsync(source.Tokens[1], entry.Id);
        Assert.Empty(context.Catalog.GetChildrenOf(folder.Id));
        Assert.Empty(failures);
    }

    private class TestLiveSource : ILiveSource, SkyCD.SDK.Capabilities.IHasSecretProperties
    {
        public LiveSourceType Type => LiveSourceType.InternetSource;

        public Task<PluginConfigurationPage?> GetFormFieldsForCreateAsync(string folderType, string? catalogPath,
            string? catalogParentId, CancellationToken cancellationToken = default) =>
            Task.FromResult<PluginConfigurationPage?>(null);

        public IReadOnlyCollection<string> SupportedFolderTypes { get; } = ["test.feed"];

        public string[] SecretPropertiesNames => ["live_secret", "skycd.test_credentials"];

        public List<ICatalogMediaToken> Tokens { get; } = [];

        public List<ICatalogMediaToken> Revoked { get; } = [];

        public CatalogRecord? LastFolder { get; private set; }

        public Task RegisterAsync(CatalogRecord folder, ICatalogMediaToken token, CancellationToken cancellationToken)
        {
            LastFolder = folder;
            Tokens.Add(token);
            return Task.CompletedTask;
        }

        public Task UnregisterAsync(ICatalogMediaToken token, CancellationToken cancellationToken)
        {
            Revoked.Add(token);
            return Task.CompletedTask;
        }
    }

    private sealed class TestFileLiveSource : TestLiveSource, IRemoteCatalogFileSession
    {
        public string? CopiedPath { get; private set; }

        public IReadOnlyList<RemoteEntry> ListDirectory(string path) => [];

        public Task CopyFileToAsync(string path, Stream destination, CancellationToken cancellationToken)
        {
            CopiedPath = path;
            return destination.WriteAsync(new byte[] { 42 }, cancellationToken).AsTask();
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public async Task MetadataOnly_RetriesPreserveCorrectionsAndReuseNestedFolders()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        SkyCD.SDK.Services.ISourceRecordImporter host = new SourceFactoryHostApi(() => viewModel);
        Assert.Equal(viewModel.CurrentCatalogPath, host.CatalogPath);
        var request = context.Request(Record("one"), Record("two"));
        await host.ImportAsync(request);
        var files = context.Catalog.GetAll().Where(entry => entry.Type == CatalogDocumentType.File).ToArray();
        Assert.Equal(2, files.Length);
        Assert.Equal(files[0].ParentId, files[1].ParentId);
        var nested = context.Catalog.Get(files[0].ParentId!);
        Assert.Equal("Albums", nested!.Name);
        Assert.Equal("Purchases", context.Catalog.Get(nested.ParentId!)!.Name);
        files[0] = files[0].WithName("Manually corrected");
        files[0].Properties["Title"] = "Manual title";
        context.Catalog.Save(files[0].Id, files[0]);
        await host.ImportAsync(request);
        Assert.Equal(5, context.Catalog.GetAll().Count);
        Assert.Equal("Manually corrected", context.Catalog.Get(files[0].Id)!.Name);
        Assert.Equal("Manual title", context.Catalog.Get(files[0].Id)!.Properties["Title"]);
        Assert.Empty(context.Queue.GetPending());
    }

    [Fact]
    public async Task CorrectionsUpdateInPlaceAndMaintainBothAncestorChains()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var firstPath = Path.Combine(context.MediaDirectory, "first.bin");
        var secondPath = Path.Combine(context.MediaDirectory, "second.bin");
        File.WriteAllBytes(firstPath, new byte[17]);
        File.WriteAllBytes(secondPath, new byte[31]);
        var original = Record("one") with { FilePath = firstPath };
        await viewModel.ImportSourceRecordsAsync(context.Request(original));
        var file = Assert.Single(context.Catalog.GetAll(), entry => entry.Type == CatalogDocumentType.File);
        var oldParent = file.ParentId!;
        Assert.Equal(file.Id, Assert.Single(context.Queue.GetPending()).EntryId);
        context.Queue.Remove(file.Id);
        file.Status = "Reviewed";
        file.UnresolvedAscdStatus = "Legacy status";
        file.Properties["UserNote"] = "Keep me";
        file.Properties["Author"] = "Retained author";
        context.Catalog.Save(file.Id, file);
        var correction = original with
        {
            Name = "Corrected.bin",
            FolderSegments = ["Corrected", "Albums"],
            FilePath = secondPath,
            Properties = new Dictionary<string, string> { ["Title"] = "Corrected title", ["skycd.purchase_date"] = "2026-12-08" }
        };
        await viewModel.ImportSourceRecordsAsync(context.Request(correction));
        var updated = Assert.Single(context.Catalog.GetAll(), entry => entry.Type == CatalogDocumentType.File);
        Assert.Equal(file.Id, updated.Id);
        Assert.Equal(correction.Name, updated.Name);
        Assert.Equal(secondPath, updated.Properties["FullName"]);
        Assert.Equal("Corrected title", updated.Properties["Title"]);
        Assert.Equal("2026-12-08", updated.Properties["skycd.purchase_date"]);
        Assert.Equal("Retained author", updated.Properties["Author"]);
        Assert.Equal("Keep me", updated.Properties["UserNote"]);
        Assert.Equal("Reviewed", updated.Status);
        Assert.Equal("Legacy status", updated.UnresolvedAscdStatus);
        Assert.NotEqual(oldParent, updated.ParentId);
        Assert.Equal(0, context.Catalog.Get(oldParent)!.Size);
        Assert.Equal(0, context.Catalog.Get(context.Catalog.Get(oldParent)!.ParentId!)!.Size);
        Assert.Equal(31, context.Catalog.Get(updated.ParentId!)!.Size);
        Assert.Equal(31, context.Catalog.Get(context.Catalog.Get(updated.ParentId!)!.ParentId!)!.Size);
        Assert.Equal(31, context.Catalog.Get("library")!.Size);
        Assert.Equal(file.Id, Assert.Single(context.Queue.GetPending()).EntryId);
        context.Queue.Remove(file.Id);
        correction = correction with { Name = "Metadata-only correction.bin" };
        await viewModel.ImportSourceRecordsAsync(context.Request(correction));
        Assert.Empty(context.Queue.GetPending());
        await viewModel.ImportSourceRecordsAsync(context.Request(correction with { FilePath = null }));
        Assert.Empty(context.Queue.GetPending());
        updated = context.Catalog.Get(file.Id)!;
        Assert.False(updated.Properties.ContainsKey("FullName"));
        Assert.Equal(0, updated.Size);
        Assert.Equal(0, context.Catalog.Get(updated.ParentId!)!.Size);
        Assert.Equal(0, context.Catalog.Get("library")!.Size);
    }

    [Fact]
    public async Task FingerprintIgnoresPropertyOrderLocalSizeAndUnacceptedProperties()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var path = Path.Combine(context.MediaDirectory, "file.bin");
        File.WriteAllBytes(path, new byte[17]);
        var original = Record("one") with
        {
            FilePath = path,
            Properties = new Dictionary<string, string> { ["Title"] = "Title", ["Author"] = "Author" }
        };
        await viewModel.ImportSourceRecordsAsync(context.Request(original));
        var file = Assert.Single(context.Catalog.GetAll(), entry => entry.Type == CatalogDocumentType.File);
        var hash = file.Properties["skycd.source_record_hash"];
        file = file.WithName("Manual name");
        file.Properties["Title"] = "Manual title";
        context.Catalog.Save(file.Id, file);
        File.WriteAllBytes(path, new byte[31]);
        await viewModel.ImportSourceRecordsAsync(context.Request(original with
        {
            FilePath = Path.Combine(context.MediaDirectory, ".", "file.bin"),
            Properties = new Dictionary<string, string>
            {
                ["Author"] = "Author",
                ["Title"] = "Title",
                ["AccessToken"] = "secret",
                ["skycd.source_id"] = "forged",
                ["skycd.source_record_id"] = "forged",
                ["skycd.source_record_hash"] = "forged"
            }
        }));
        var unchanged = context.Catalog.Get(file.Id)!;
        Assert.Equal("Manual name", unchanged.Name);
        Assert.Equal("Manual title", unchanged.Properties["Title"]);
        Assert.Equal(17, unchanged.Size);
        Assert.Equal(hash, unchanged.Properties["skycd.source_record_hash"]);
        Assert.False(unchanged.Properties.ContainsKey("AccessToken"));
    }

    [Theory]
    [InlineData("type")]
    [InlineData("source")]
    [InlineData("record")]
    public async Task IdentityCollisionRejectsEntireBatch(string mismatch)
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        await viewModel.ImportSourceRecordsAsync(context.Request(Record("one")));
        var file = Assert.Single(context.Catalog.GetAll(), entry => entry.Type == CatalogDocumentType.File);
        if (mismatch == "type")
            file = new CatalogDocument { Id = file.Id, Name = "Unrelated", Type = CatalogDocumentType.Folder, Properties = file.Properties };
        else file.Properties[mismatch == "source" ? "skycd.source_id" : "skycd.source_record_id"] = "unrelated";
        context.Catalog.Save(file.Id, file);
        var count = context.Catalog.GetAll().Count;
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
            context.Request(Record("new"), Record("one"))));
        Assert.Equal(count, context.Catalog.GetAll().Count);
        Assert.Equal(file.Name, context.Catalog.Get(file.Id)!.Name);
        Assert.Empty(context.Queue.GetPending());
    }

    [Fact]
    public async Task InvalidBatchDoesNotWritePlannedCorrectionsOrFolders()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        await viewModel.ImportSourceRecordsAsync(context.Request(Record("one")));
        var file = Assert.Single(context.Catalog.GetAll(), entry => entry.Type == CatalogDocumentType.File);
        var count = context.Catalog.GetAll().Count;
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(context.Request(
            Record("one") with { Name = "Correction", FolderSegments = ["New parent"] },
            Record("invalid") with { Name = ".." })));
        Assert.Equal(count, context.Catalog.GetAll().Count);
        Assert.Equal(file.Name, context.Catalog.Get(file.Id)!.Name);
        Assert.Equal(file.ParentId, context.Catalog.Get(file.Id)!.ParentId);
    }

    [Fact]
    public async Task OwnedDraftWithoutFingerprintIsRefreshedOnce()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        await viewModel.ImportSourceRecordsAsync(context.Request(Record("one")));
        var file = Assert.Single(context.Catalog.GetAll(), entry => entry.Type == CatalogDocumentType.File);
        file.Properties.Remove("skycd.source_record_hash");
        context.Catalog.Save(file.Id, file.WithName("Draft"));
        await viewModel.ImportSourceRecordsAsync(context.Request(Record("one")));
        Assert.Equal("one.album", context.Catalog.Get(file.Id)!.Name);
        Assert.True(context.Catalog.Get(file.Id)!.Properties.ContainsKey("skycd.source_record_hash"));
    }

    [Fact]
    public async Task ExistingFoldersAreReusedAndRecordIdentityIsScopedBySource()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        context.Catalog.Save("existing", new CatalogDocument
        {
            Id = "existing",
            ParentId = "library",
            Name = "Purchases",
            Type = CatalogDocumentType.Folder
        });
        var request = context.Request(Record("same-record"));
        await viewModel.ImportSourceRecordsAsync(request);
        await viewModel.ImportSourceRecordsAsync(request with { SourceId = "another-source" });
        Assert.Equal("existing", Assert.Single(context.Catalog.GetChildrenOf("library")).Id);
        var albums = Assert.Single(context.Catalog.GetChildrenOf("existing"));
        Assert.Equal(2, context.Catalog.GetChildrenOf(albums.Id).Count);
        await viewModel.ImportSourceRecordsAsync(context.Request(Record("same-record") with { Name = "Corrected" }));
        var files = context.Catalog.GetChildrenOf(albums.Id);
        Assert.Equal("Corrected", Assert.Single(files, entry => (string?)entry.Properties["skycd.source_id"] == request.SourceId).Name);
        Assert.Equal("same-record.album", Assert.Single(files, entry => (string?)entry.Properties["skycd.source_id"] == "another-source").Name);
    }

    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("/absolute")]
    [InlineData("C:\\absolute")]
    [InlineData("nested/name")]
    [InlineData("nested\\name")]
    [InlineData("NUL.txt")]
    [InlineData("COM1")]
    [InlineData("LPT².txt")]
    [InlineData("trailing.")]
    [InlineData("trailing ")]
    public async Task InvalidSegment_RejectsEntireBatch(string invalid)
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
            context.Request(Record("valid"), Record("invalid") with { FolderSegments = [invalid] })));
        Assert.Single(context.Catalog.GetAll());
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
            context.Request(Record("invalid") with { Name = invalid })));
        Assert.Single(context.Catalog.GetAll());
    }

    [Fact]
    public async Task PhysicalFile_IsValidatedAndItsSizeReachesAncestors()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var path = Path.Combine(context.MediaDirectory, "download.bin");
        File.WriteAllBytes(path, new byte[17]);
        await viewModel.ImportSourceRecordsAsync(context.Request(Record("one") with { FilePath = path }));
        var file = Assert.Single(context.Catalog.GetAll(), entry => entry.Type == CatalogDocumentType.File);
        Assert.Equal(path, file.Properties["FullName"]);
        Assert.Equal(17, file.Size);
        Assert.Equal(17, context.Catalog.Get(file.ParentId!)!.Size);
        Assert.Equal(17, context.Catalog.Get("library")!.Size);
    }

    [Fact]
    public async Task OutsideOrMissingPhysicalFile_IsRejected()
    {
        using var context = new TestContext();
        using var outside = new TestWorkspace();
        using var viewModel = context.CreateViewModel();
        var outsidePath = Path.Combine(outside.Root, "outside.bin");
        File.WriteAllText(outsidePath, "outside");
        foreach (var path in new[] { outsidePath, Path.Combine(context.MediaDirectory, "missing.bin"), "relative.bin" })
        {
            await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
                context.Request(Record("one") with { FilePath = path })));
        }
        Assert.Single(context.Catalog.GetAll());
    }

    [Fact]
    public async Task SymlinkInAnyParent_IsRejectedEvenWhenItPointsInsideDestination()
    {
        if (OperatingSystem.IsWindows()) return;
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var real = Directory.CreateDirectory(Path.Combine(context.MediaDirectory, "real")).FullName;
        File.WriteAllText(Path.Combine(real, "download.bin"), "payload");
        var link = Path.Combine(context.MediaDirectory, "link");
        Directory.CreateSymbolicLink(link, real);
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
            context.Request(Record("one") with { FilePath = Path.Combine(link, "download.bin") })));
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
            context.Request(Record("one")) with { DestinationFolder = link }));
        Assert.Single(context.Catalog.GetAll());
    }

    [Fact]
    public async Task CatalogSwitchWhileWaitingForGate_CannotWrite()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        Task? import = null;
        DatabaseGate.Run(context.Catalog.Collection.Database, () =>
        {
            import = viewModel.ImportSourceRecordsAsync(context.Request(Record("one")));
            viewModel.CurrentCatalogPath = Path.Combine(context.MediaDirectory, "other.scd");
        });
        await Assert.ThrowsAsync<SourceRecordImportException>(() => import!);
        Assert.Single(context.Catalog.GetAll());
        Assert.Empty(context.Queue.GetPending());
    }

    [Fact]
    public async Task WrongCatalogLoadingAndNonWritableCatalogs_AreRejected()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
            context.Request(Record("one")) with { CatalogPath = "another.scd" }));
        viewModel.SetFileFormatAvailability(true, false, false);
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(context.Request(Record("one"))));
        viewModel.SetFileFormatAvailability(true, true, true);
        viewModel.BeginCatalogLoad();
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(context.Request(Record("one"))));
        Assert.Single(context.Catalog.GetAll());
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("file")]
    public async Task InvalidSelectedParent_DoesNotFallBackToRoot(string parent)
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        context.Catalog.Save("file", new CatalogDocument { Id = "file", Name = "file", ParentId = "library", Type = CatalogDocumentType.File });
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
            context.Request(Record("one")) with { CatalogParentId = parent }));
        Assert.Equal(2, context.Catalog.GetAll().Count);
    }

    [Fact]
    public async Task MetadataCannotSmugglePathsSecretsOrSourceIdentity()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var record = Record("one") with
        {
            Properties = new Dictionary<string, string>
            {
                ["FullName"] = "/etc/passwd",
                ["Path"] = "/etc",
                ["AccessToken"] = "secret",
                ["skycd.source_id"] = "forged",
                ["skycd.source_record_id"] = "forged",
                ["skycd.source_record_hash"] = "forged",
                ["Title"] = "Purchased album"
            }
        };
        await viewModel.ImportSourceRecordsAsync(context.Request(record));
        var file = Assert.Single(context.Catalog.GetAll(), entry => entry.Type == CatalogDocumentType.File);
        Assert.False(file.Properties.ContainsKey("FullName"));
        Assert.False(file.Properties.ContainsKey("Path"));
        Assert.False(file.Properties.ContainsKey("AccessToken"));
        Assert.Equal("purchase-source", file.Properties["skycd.source_id"]);
        Assert.Equal("one", file.Properties["skycd.source_record_id"]);
        Assert.NotEqual("forged", file.Properties["skycd.source_record_hash"]);
        Assert.Equal("Purchased album", file.Properties["Title"]);
    }

    [Fact]
    public async Task SourceFolderState_IsProtectedAndPortableAndRemovalKeepsImports()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var manager = new SkyCD.Plugin.Runtime.Managers.FileFormatManager([],
            secretPropertyProviders: [new SecretFields()], protectionPassword: () => "portable password");
        context.Catalog.PrepareForStorage = manager.ProtectForStorage;
        var previousPassword = SkyCD.Plugin.Runtime.Security.CatalogPropertyProtection.CatalogPassword;
        try
        {
            SkyCD.Plugin.Runtime.Security.CatalogPropertyProtection.CatalogPassword = "portable password";
            var host = new SourceFactoryHostApi(() => viewModel);
            var state = new SourceFolderState("purchase-source", "library", "Purchase Inbox",
                new Dictionary<string, string> { [SecretFields.Key] = "imap credential" });
            await host.SaveFolderAsync(context.CatalogPath, state);
            var stored = Assert.Single(context.Catalog.GetChildrenOf("library"));
            Assert.NotEqual("imap credential", stored.Properties[SecretFields.Key]);
            Assert.True(SkyCD.Plugin.Runtime.Security.CatalogPropertyProtection.IsEncrypted(stored.Properties[SecretFields.Key]));
            await host.ImportAsync(context.Request(Record("one")));
            Assert.Single(context.Catalog.GetChildrenOf(stored.Id));

            viewModel.CurrentCatalogPath = Path.Combine(context.MediaDirectory, "moved.ascd");
            var freshHost = new SourceFactoryHostApi(() => viewModel);
            var restored = Assert.Single(await freshHost.ReadFoldersAsync(viewModel.CurrentCatalogPath));
            Assert.Equal("imap credential", restored.Properties[SecretFields.Key]);
            SkyCD.Plugin.Runtime.Security.CatalogPropertyProtection.CatalogPassword = "wrong password";
            await Assert.ThrowsAsync<SourceRecordImportException>(() => freshHost.ReadFoldersAsync(viewModel.CurrentCatalogPath));
            SkyCD.Plugin.Runtime.Security.CatalogPropertyProtection.CatalogPassword = "portable password";
            await freshHost.SaveFolderAsync(viewModel.CurrentCatalogPath, restored with { Properties = new Dictionary<string, string>() });
            Assert.Empty(Assert.Single(await freshHost.ReadFoldersAsync(viewModel.CurrentCatalogPath)).Properties);
            Assert.Single(context.Catalog.GetAll(), entry => entry.Type == CatalogDocumentType.File);
        }
        finally
        {
            SkyCD.Plugin.Runtime.Security.CatalogPropertyProtection.CatalogPassword = previousPassword;
        }
    }

    [Fact]
    public async Task SourceFolderState_AscdRoundTripToIndependentDatabaseNeedsOnlyCatalogPassword()
    {
        const string password = "portable catalog password";
        const string credential = "unique-imap-credential-for-portability";
        using var transfer = new TestWorkspace();
        var path = transfer.GetPath("portable.ascd");
        var previousPassword = CatalogPropertyProtection.CatalogPassword;
        var previousDefaultPassword = CatalogPropertyProtection.DefaultPassword;
        var previousNextSavePassword = CatalogPropertyProtection.NextSavePassword;
        try
        {
            CatalogPropertyProtection.CatalogPassword = password;
            CatalogPropertyProtection.DefaultPassword = null;
            CatalogPropertyProtection.NextSavePassword = null;
            string sourceAppData;
            string sourceFolderId;
            string encryptedState;
            using (var sourceSandbox = new AppDataSandbox())
            using (var source = new TestContext())
            using (var sourceViewModel = source.CreateViewModel())
            {
                sourceAppData = sourceSandbox.Root;
                var formats = new FileFormatManager([LegacyAscdReaderFixture.CreateReader()],
                    secretPropertyProviders: [new SecretFields()], protectionPassword: () => password);
                source.Catalog.PrepareForStorage = formats.ProtectForStorage;
                var sourceHost = new SourceFactoryHostApi(() => sourceViewModel);
                await sourceHost.SaveFolderAsync(source.CatalogPath,
                    new SourceFolderState("purchase-source", "library", "Purchase Inbox",
                        new Dictionary<string, string> { [SecretFields.Key] = credential }));
                var folder = Assert.Single(source.Catalog.GetChildrenOf("library"));
                sourceFolderId = folder.Id;
                encryptedState = Assert.IsType<string>(folder.Properties[SecretFields.Key]);
                Assert.True(CatalogPropertyProtection.IsEncrypted(encryptedState));
                Assert.True(await new CatalogSaveService(formats).SaveAsync(path, source.Catalog.GetAll(), [],
                    _ => throw new InvalidOperationException("Source folder properties must be representable."),
                    selectedFormatId: "legacy-ascd"));
            }

            // The source database and all of its machine-local application data are gone.
            Assert.False(Directory.Exists(sourceAppData));
            using (var stream = File.OpenRead(path))
            using (var deflate = new DeflateStream(stream, CompressionMode.Decompress))
            using (var reader = new StreamReader(deflate))
            {
                var payload = await reader.ReadToEndAsync();
                Assert.Contains(SecretFields.Key, payload);
                Assert.DoesNotContain(credential, payload);
                Assert.DoesNotContain(password, payload);
            }

            CatalogPropertyProtection.CatalogPassword = null;
            using var destinationSandbox = new AppDataSandbox();
            Assert.Empty(Directory.GetFileSystemEntries(destinationSandbox.Root));
            using var destinationDatabase = new DatabaseManager();
            using var destinationConnection = destinationDatabase.Connect("default",
                Path.Combine(destinationSandbox.Root, "fresh-profile"));
            var destinationRepositories = new RepositoryManager(destinationDatabase);
            var destination = Assert.IsType<CatalogDocumentRepository>(destinationRepositories.For<CatalogDocument>());
            Assert.Empty(destination.GetAll());
            var freshFormats = new FileFormatManager([LegacyAscdReaderFixture.CreateReader()],
                secretPropertyProviders: [new SecretFields()], protectionPassword: () => null);
            var entries = await new CatalogLoadService(freshFormats).LoadAsync(path,
                (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
            foreach (var entry in entries)
            {
                destination.Save(entry.Id, entry);
            }

            var reloadedFolder = Assert.Single(destination.GetChildrenOf("library"));
            Assert.Equal(sourceFolderId, reloadedFolder.Id);
            Assert.Equal(encryptedState, reloadedFolder.Properties[SecretFields.Key]);
            Assert.True(CatalogPropertyProtection.IsEncrypted(reloadedFolder.Properties[SecretFields.Key]));
            using var destinationViewModel = new MainWindowViewModel(destinationRepositories) { CurrentCatalogPath = path };
            var destinationHost = new SourceFactoryHostApi(() => destinationViewModel);
            CatalogPropertyProtection.CatalogPassword = "wrong password";
            await Assert.ThrowsAsync<SourceRecordImportException>(() => destinationHost.ReadFoldersAsync(path));
            CatalogPropertyProtection.CatalogPassword = password;
            var restored = Assert.Single(await destinationHost.ReadFoldersAsync(path));
            Assert.Equal(credential, restored.Properties[SecretFields.Key]);
        }
        finally
        {
            CatalogPropertyProtection.CatalogPassword = previousPassword;
            CatalogPropertyProtection.DefaultPassword = previousDefaultPassword;
            CatalogPropertyProtection.NextSavePassword = previousNextSavePassword;
        }
    }

    [Fact]
    public async Task SourceFolderState_RejectsStaleCatalogAndIdentityOverrides()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new SourceFolderState("purchase-source", "library", "Purchase Inbox", new Dictionary<string, string>());
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.SaveSourceFolderAsync("stale.ascd", state));
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ReadSourceFoldersAsync("stale.ascd"));
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.SaveSourceFolderAsync(context.CatalogPath,
            state with { Properties = new Dictionary<string, string> { ["skycd.source_id"] = "forged" } }));
        Assert.Single(context.Catalog.GetAll());
    }

    private sealed class SecretFields : SkyCD.SDK.Capabilities.IHasSecretProperties
    {
        internal const string Key = "skycd.purchase_inbox_state";
        public string[] SecretPropertiesNames => [Key];
    }

    private static SourceRecord Record(string id) => new(id, ["Purchases", "Albums"], id + ".album", null,
        new Dictionary<string, string>());

    private sealed class TestContext : IDisposable
    {
        private readonly Container container = new();
        private readonly TestWorkspace workspace = new();

        public TestContext()
        {
            // macOS may expose the temporary directory through a symlink such as /var.
            MediaDirectory = ResolveWorkspacePath(new DirectoryInfo(workspace.Root));
            new CouchbaseServiceRegistrator().RegisterServices(container);
            Repositories = container.Resolve<RepositoryManager>();
            Catalog = (CatalogDocumentRepository)Repositories.For<CatalogDocument>();
            Queue = (CaptureMetadataQueueRepository)Repositories.For<CaptureMetadataQueueDocument>();
            Catalog.Save("library", new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder });
        }

        public RepositoryManager Repositories { get; }
        public CatalogDocumentRepository Catalog { get; }
        public CaptureMetadataQueueRepository Queue { get; }
        public string MediaDirectory { get; }
        public string CatalogPath => Path.Combine(MediaDirectory, "purchases.scd");
        public MainWindowViewModel CreateViewModel() => new(Repositories) { CurrentCatalogPath = CatalogPath };
        public SourceRecordImport Request(params SourceRecord[] records) => new(CatalogPath, "purchase-source", null, MediaDirectory, records);

        private static string ResolveWorkspacePath(DirectoryInfo directory)
        {
            if (directory.Parent is not { } parent)
                return directory.FullName;
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0 &&
                directory.ResolveLinkTarget(returnFinalTarget: true) is DirectoryInfo target)
                return ResolveWorkspacePath(target);
            return Path.Combine(ResolveWorkspacePath(parent), directory.Name);
        }

        public void Dispose()
        {
            try { container.Resolve<DatabaseManager>().GetDatabase().Close(); }
            catch (Exception exception) when (exception is CouchbaseException or InvalidOperationException) { }
            container.Dispose();
            workspace.Dispose();
        }
    }
}

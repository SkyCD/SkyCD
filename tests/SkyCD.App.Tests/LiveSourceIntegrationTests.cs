using SkyCD.SDK.Extensions;
using SkyCD.Core.Catalog;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.BackgroundServices;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Exceptions;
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

public sealed class LiveSourceIntegrationTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();

    public void Dispose() => sandbox.Dispose();

    [Fact]
    public async Task CatalogQueryUpdatesSharedPropertiesAcrossPluginsInItsOriginalCatalog()
    {
        using var context = new TestContext();
        using var viewModel = MainWindowViewModel.CreateNewCatalog(context.Repositories);
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        var loans = host.ForPlugin("skycd.loans");
        var other = host.ForPlugin("skycd.other");
        foreach (var id in new[] { "one", "two", "three", "other" })
        {
            context.Catalog.Save(id, new CatalogDocument
            {
                Id = id,
                Name = id == "other" ? "unselected" : "disc",
                Type = CatalogDocumentType.Media
            });
        }

        Assert.Equal(1, await other.QueryDocuments().Where(item => item.Id == "one")
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Properties["loan_state"], "already set")));
        var available = loans.QueryDocuments()
            .Where(item => item.Name == "disc" && (string?)item.Properties["loan_state"] == null);
        Assert.Equal(2, await available.ExecuteUpdateAsync(setters => setters
            .SetProperty(item => item.Properties["loan_state"], "checked out")
            .SetProperty(item => item.Properties["loan_note"], "municipal library")));
        Assert.Equal(0, await available.ExecuteUpdateAsync(setters =>
            setters.SetProperty(item => item.Properties["loan_state"], "stale")));
        Assert.Equal("already set", (await loans.GetDocumentAsync("one"))!.Properties.GetValueOrDefault("loan_state"));
        Assert.Equal("checked out", (await other.GetDocumentAsync("two"))!.Properties.GetValueOrDefault("loan_state"));
        Assert.Null((await loans.GetDocumentAsync("other"))!.Properties.GetValueOrDefault("loan_state"));

        var history = System.Text.Json.JsonSerializer.SerializeToElement(new { loanDate = "2026-12-16" });
        var item = other.QueryDocuments().Where(record => record.Id == "one");
        Assert.Equal(1, await item.ExecuteUpdateAsync(setters =>
            setters.SetProperty(record => record.Properties["loan_history"], history)));
        var stored = (await loans.GetDocumentAsync("one"))!.Properties["loan_history"];
        Assert.Equal("2026-12-16", System.Text.Json.JsonSerializer.SerializeToElement(stored)
            .GetProperty("loanDate").GetString());

        var checkedOut = other.QueryDocuments().Where(item => (string?)item.Properties["loan_state"] == "checked out");
        var records = await checkedOut.ToListAsync();
        Assert.Equal(2, records.Count);
        Assert.All(records, record => Assert.Equal("municipal library", record.Properties["loan_note"]));
        await Assert.ThrowsAnyAsync<NotSupportedException>(async () =>
            await checkedOut.ExecuteUpdateAsync(setters => setters.SetProperty(
                item => item.Name, "must not rename the item")));

        state.Attach(null);
        Assert.Equal(0, await checkedOut.ExecuteUpdateAsync(setters =>
            setters.SetProperty(item => item.Properties["loan_state"], null)));
    }

    [Fact]
    public async Task CreatingLiveSourceInEmptyCatalogDoesNotCreateLibraryRecord()
    {
        using var context = new TestContext();
        using var viewModel = MainWindowViewModel.CreateNewCatalog(context.Repositories);
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];

        await host.CreateSourceFolderAsync(source, state.Generation, null, "Feed", "test.feed",
            new Dictionary<string, string?>(), null, sources, CancellationToken.None);

        var folder = Assert.Single(context.Catalog.GetAll());
        Assert.Equal("Feed", folder.Name);
        Assert.Null(folder.ParentId);
        Assert.Null(context.Catalog.Get("library"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SourceProviderRunsForTheLifetimeOfItsFolders(bool shutdown)
    {
        using var context = new TestContext();
        using var viewModel = MainWindowViewModel.CreateNewCatalog(context.Repositories);
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var backgroundServices = new AppBackgroundServiceHost([]);
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception,
            backgroundServiceHost: backgroundServices);

        await host.CreateSourceFolderAsync(source, state.Generation, null, "Feed", "test.feed",
            new Dictionary<string, string?>(), null, [("skycd.test", source)], CancellationToken.None);
        await host.SynchronizeAsync([("skycd.test", source)]);

        if (shutdown)
        {
            await backgroundServices.StopAsync(CancellationToken.None);
        }
        else
        {
            await host.SynchronizeAsync([]);
        }

        Assert.Equal(["start", "register", "unregister", "stop"], source.Lifecycle);
    }

    [Fact]
    public async Task CreatingLiveSourceAtRootDoesNotUseAnExistingRootAsParent()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];

        await host.CreateSourceFolderAsync(source, state.Generation, null, "Feed", "test.feed",
            new Dictionary<string, string?>(), null, sources, CancellationToken.None);

        Assert.NotNull(context.Catalog.Get("library"));
        var folder = Assert.Single(context.Catalog.GetAll(), entry => entry.Name == "Feed");
        Assert.Null(folder.ParentId);
    }

    [Fact]
    public async Task CreatingLiveSourceFolderPersistsSettingsAndRegistersOnlyAfterValidation()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource();
        var failures = new List<Exception>();
        var background = new AppBackgroundServiceHost([]);
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => failures.Add(exception),
            backgroundServiceHost: background);
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];
        var settings = new Dictionary<string, string?> { ["filter"] = "documents" };
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.CreateSourceFolderAsync(source, state.Generation,
            "library", "Feed", "test.feed", settings, null, sources, cancellation.Token));
        await Assert.ThrowsAsync<SourceRecordImportException>(() => host.CreateSourceFolderAsync(source, state.Generation,
            "missing", "Feed", "test.feed", settings, null, sources, CancellationToken.None));
        await Assert.ThrowsAsync<SourceRecordImportException>(() => host.CreateSourceFolderAsync(new TestLiveSource(),
            state.Generation, "library", "Feed", "test.feed", settings, null, sources, CancellationToken.None));
        Assert.Empty(context.Catalog.GetChildrenOf("library"));
        Assert.Empty(source.Tokens);

        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Feed", "test.feed", settings,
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

        await background.StopAsync(CancellationToken.None);
        Assert.Equal(source.Tokens, source.Revoked);
        Assert.Empty(failures);
    }

    [Fact]
    public async Task CreatingLiveSourceFolderInUnsavedCatalogRejectsAnEarlierGeneration()
    {
        using var context = new TestContext();
        using var viewModel = MainWindowViewModel.CreateNewCatalog(context.Repositories);
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource { Type = LiveSourceType.SourceFactory };
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];
        var settings = new Dictionary<string, string?>();
        var replacedGeneration = state.Generation;
        state.AdvanceGeneration();

        await Assert.ThrowsAsync<SourceRecordImportException>(() => host.CreateSourceFolderAsync(source,
            replacedGeneration, null, "Capture", "test.feed", settings, context.MediaDirectory, sources, CancellationToken.None));
        Assert.Empty(context.Catalog.GetAll());
        Assert.Empty(source.Tokens);

        await host.CreateSourceFolderAsync(source, state.Generation, null, "Capture", "test.feed",
            settings, context.MediaDirectory, sources, CancellationToken.None);
        var frame = Path.Combine(context.MediaDirectory, "frame.jpg");
        await File.WriteAllBytesAsync(frame, [42]);
        await host.ForPlugin("skycd.test").UpsertAsync(Assert.Single(source.Tokens),
            new CatalogRecord("frame", "frame.jpg", CatalogRecordKind.File) { SourceFilePath = frame });

        Assert.Null(viewModel.CurrentCatalogPath);
        Assert.True(viewModel.IsDirtyDocument);
        Assert.Equal("frame.jpg", Assert.Single(context.Catalog.GetChildrenOf(source.LastFolder!.Id)).Name);
    }

    [Fact]
    public async Task PausedCaptureFolderRejectsWritesAndResumesWithANewToken()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var source = new TestLiveSource { Type = LiveSourceType.SourceFactory };
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];
        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Front door", "test.feed",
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
        Assert.Equal(physicalPath, frame.Properties[KnownPropertyKeys.FullName]);
        Assert.Equal(frame.Size, dateFolder.Size);
        Assert.Equal(frame.Size, context.Catalog.Get(folder.Id)!.Size);
        Assert.Equal(frame.Id, Assert.Single(context.Queue.GetPending()).EntryId);
        context.Queue.Remove(frame.Id);

        await service.UpsertAsync(second, record);
        Assert.Equal(frame.Id, Assert.Single(context.Catalog.GetChildrenOf(dateFolder.Id)).Id);
        Assert.Empty(context.Queue.GetPending());

        viewModel.BeginCatalogLoad();
        try
        {
            await Assert.ThrowsAsync<InvalidCatalogMediaTokenException>(() =>
                service.UpsertAsync(second, record with { Id = "while-loading" }));
        }
        finally
        {
            viewModel.EndCatalogLoad();
        }

        Assert.Single(context.Catalog.GetChildrenOf(dateFolder.Id));
        await service.DeleteAsync(second, record.Id);
        Assert.Empty(context.Catalog.GetChildrenOf(dateFolder.Id));
        Assert.Equal(0, context.Catalog.Get(dateFolder.Id)!.Size);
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
        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Capture", "test.feed",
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
        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Feed", "test.feed",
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
        var original = Assert.Single(context.Catalog.GetChildrenOf(files.Id));
        Assert.Equal("file.txt", original.Name);
        var moved = record with { Path = "remote/archive/file.txt" };
        await service.UpsertAsync(token, moved);
        await service.UpsertAsync(token, moved);
        var archive = Assert.Single(context.Catalog.GetChildrenOf(remote.Id), entry => entry.Name == "archive");
        Assert.Empty(context.Catalog.GetChildrenOf(files.Id));
        Assert.Equal(original.Id, Assert.Single(context.Catalog.GetChildrenOf(archive.Id)).Id);
        await service.DeleteAsync(token, "asset");
        Assert.Empty(context.Catalog.GetChildrenOf(archive.Id));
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

        await host.CreateSourceFolderAsync(source, state.Generation, "library", "First", "test.feed",
            settings, null, sources, CancellationToken.None);
        var first = source.LastFolder!;
        var firstToken = Assert.Single(source.Tokens);
        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Second", "test.feed",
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

        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Default", "test.feed",
            new Dictionary<string, string?> { [InternetSourceRefreshSettings.LiveAutomaticSyncKey] = "False" },
            null, sources, CancellationToken.None);
        var defaultFolder = source.LastFolder!;
        var defaultToken = Assert.Single(source.Tokens);
        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Opted in", "test.feed",
            new Dictionary<string, string?> { [InternetSourceRefreshSettings.LiveAutomaticSyncKey] = "True" }, null, sources,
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

        await viewModel.ToggleInternetSourceRefreshCommand.ExecuteAsync(defaultFolder.Id);
        await host.SynchronizeAsync(sources);
        await host.RefreshDueSourcesAsync(sources, due.AddSeconds(20), CancellationToken.None);
        Assert.Same(defaultToken, source.Revoked[^1]);
        Assert.Equal("Default", source.LastFolder?.Name);
        Assert.Equal(4, source.Tokens.Count);

        await viewModel.ToggleInternetSourceRefreshCommand.ExecuteAsync(defaultFolder.Id);
        await host.SynchronizeAsync(sources);
        var lastDefaultToken = source.Tokens[^1];
        await host.RefreshDueSourcesAsync(sources, due.AddHours(2), CancellationToken.None);
        Assert.DoesNotContain(lastDefaultToken, source.Revoked);
        Assert.Equal("Opted in", source.LastFolder?.Name);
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
            await host.CreateSourceFolderAsync(source, state.Generation, "library", "Inbox", "test.feed",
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
            await host.CreateSourceFolderAsync(source, state.Generation, "library", "Feed", "test.feed",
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
            var lookup = Assert.IsType<CatalogRecord>(await service.GetDocumentAsync(stored.Id));
            Assert.Equal(read.ParentId, lookup.ParentId);
            Assert.False(lookup.Properties.ContainsKey("live_secret"));
            Assert.Null(await service.GetDocumentAsync("missing-record"));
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
        var changes = new List<(OpenCatalogChange Change, int Registrations)>();
        state.Changed += (_, change) => changes.Add((change, source.Tokens.Count));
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
        Assert.Equal((OpenCatalogChange.Changed, 1), Assert.Single(changes));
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
        Assert.Equal(new[] { (OpenCatalogChange.Changed, 1), (OpenCatalogChange.Changed, 2) }, changes);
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

    [Fact]
    public async Task DocumentLookupAwaitsTheDatabaseAndHonorsCancellation()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        var service = host.ForPlugin("skycd.test");
        var gateHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseGate = new ManualResetEventSlim();
        using var cancellation = new CancellationTokenSource();
        var holder = Task.Run(() => DatabaseGate.Run(context.Catalog.Collection.Database, () =>
        {
            gateHeld.SetResult();
            Assert.True(releaseGate.Wait(TimeSpan.FromSeconds(5)));
        }));

        try
        {
            await gateHeld.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var lookup = service.GetDocumentAsync("library", cancellation.Token);
            Assert.False(lookup.IsCompleted);
            cancellation.Cancel();
            releaseGate.Set();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup);
        }
        finally
        {
            releaseGate.Set();
            await holder;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefreshUpdatesOnlyTheViewedSourceAndUnlocksTheView(bool fails)
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new OpenCatalogState();
        var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        viewModel.AttachOpenCatalogState(state, host);
        var source = new TestRefreshableLiveSource();
        (string PluginId, ILiveSource Source)[] sources = [("skycd.test", source)];
        await host.CreateSourceFolderAsync(source, state.Generation, "library", "First", "test.feed",
            new Dictionary<string, string?>(), null, sources, CancellationToken.None);
        var first = source.LastFolder!;
        var firstToken = Assert.Single(source.Tokens);
        await host.CreateSourceFolderAsync(source, state.Generation, "library", "Second", "test.feed",
            new Dictionary<string, string?>(), null, sources, CancellationToken.None);
        await host.ForPlugin("skycd.test").UpsertAsync(firstToken,
            new CatalogRecord($"/{first.Id}/reports/old.txt", "old.txt", CatalogRecordKind.File) { Path = "reports/old.txt" });
        var directory = Assert.Single(context.Catalog.GetChildrenOf(first.Id));
        var sourceFolder = Assert.IsType<CatalogDocument>(context.Catalog.Get(first.Id));
        context.Catalog.Save(first.Id, sourceFolder.WithName("Current source name"));
        viewModel.SelectedTreeNode = Flatten(viewModel.TreeNodes).Single(node => node.Key == "library");
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.False(source.Started.Task.IsCompleted);

        viewModel.SelectedTreeNode = Flatten(viewModel.TreeNodes).Single(node => node.Key == directory.Id);
        viewModel.IsStatusBarVisible = false;
        var progressReported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.ProgressValue) && viewModel.ProgressValue == 42)
            {
                progressReported.TrySetResult();
            }
        };

        var refresh = viewModel.RefreshCommand.ExecuteAsync(null);
        await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await progressReported.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(viewModel.IsCatalogInteractionEnabled);
        Assert.True(viewModel.IsStatusBarShown);
        Assert.True(viewModel.IsProgressVisible);
        var refreshedFolder = Assert.IsType<CatalogRecord>(source.RefreshedFolder);
        Assert.Equal(first.Id, refreshedFolder.Id);
        Assert.Equal(first.ParentId, refreshedFolder.ParentId);
        Assert.Equal("Current source name", refreshedFolder.Name);
        Assert.Same(firstToken, source.RefreshedToken);

        var newFile = new CatalogDocument
        {
            Id = "refreshed-file",
            Name = "new.txt",
            ParentId = directory.Id,
            Type = CatalogDocumentType.File
        };
        context.Catalog.Save(newFile.Id, newFile);
        if (fails)
        {
            source.Finished.SetException(new IOException("The source could not be refreshed."));
        }
        else
        {
            source.Finished.SetResult();
        }
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(directory.Id, viewModel.SelectedTreeNode?.Key);
        Assert.Contains(viewModel.BrowserItems, entry => entry.Id == newFile.Id);
        Assert.True(viewModel.IsCatalogInteractionEnabled);
        Assert.False(viewModel.IsProgressVisible);
        Assert.False(viewModel.IsStatusBarShown);
    }

    private static IEnumerable<BrowserTreeNode> Flatten(IEnumerable<BrowserTreeNode> nodes) =>
        nodes.SelectMany(node => Flatten(node.Children).Prepend(node));

    private sealed class TestRefreshableLiveSource : TestLiveSource
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CatalogRecord? RefreshedFolder { get; private set; }
        public ICatalogMediaToken? RefreshedToken { get; private set; }

        public override Task RefreshAsync(CatalogRecord folder, ICatalogMediaToken token, IProgress<int>? progress,
            CancellationToken cancellationToken)
        {
            RefreshedFolder = folder;
            RefreshedToken = token;
            progress?.Report(42);
            Started.SetResult();
            return Finished.Task.WaitAsync(cancellationToken);
        }
    }

    private class TestLiveSource : ILiveSource, SkyCD.SDK.Capabilities.IHasSecretProperties
    {
        public LiveSourceType Type { get; init; } = LiveSourceType.InternetSource;

        public Task<PluginConfigurationPage?> GetFormFieldsForCreateAsync(string folderType, string? catalogPath,
            string? catalogParentId, CancellationToken cancellationToken = default) =>
            Task.FromResult<PluginConfigurationPage?>(null);

        public IReadOnlyCollection<string> SupportedFolderTypes { get; } = ["test.feed"];

        public string[] SecretPropertiesNames => ["live_secret", "skycd.test_credentials"];

        public List<ICatalogMediaToken> Tokens { get; } = [];

        public List<ICatalogMediaToken> Revoked { get; } = [];

        public CatalogRecord? LastFolder { get; private set; }

        public List<string> Lifecycle { get; } = [];

        public Task StartAsync(CancellationToken cancellationToken)
        {
            Lifecycle.Add("start");
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            Lifecycle.Add("stop");
            return Task.CompletedTask;
        }

        public Task RegisterAsync(CatalogRecord folder, ICatalogMediaToken token, CancellationToken cancellationToken)
        {
            Lifecycle.Add("register");
            LastFolder = folder;
            Tokens.Add(token);
            return Task.CompletedTask;
        }

        public virtual Task RefreshAsync(CatalogRecord folder, ICatalogMediaToken token, IProgress<int>? progress,
            CancellationToken cancellationToken) => Task.CompletedTask;

        public Task UnregisterAsync(ICatalogMediaToken token, CancellationToken cancellationToken)
        {
            Lifecycle.Add("unregister");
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

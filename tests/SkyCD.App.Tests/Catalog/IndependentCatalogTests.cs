using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.Persistence;
using DryIoc;
using SkyCD.App.DependencyInjection;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Catalog;

using SkyCD.SDK.Database.Catalog.Queries;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Database.ActionLog;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.App.Tests;

public sealed class IndependentCatalogTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IndependentCatalogTransactionCommitsOrRollsBackOnCancellation(bool commit)
    {
        using var sandbox = new AppDataSandbox();
        using var container = new Container();
        HostDatabaseSetup.RegisterServices(container);
        var databases = container.Resolve<DatabaseManager>();
        using var host = new CatalogServiceHost(new OpenCatalogState(), () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: databases);
        var catalogs = host.ForPlugin("catalog-test");
        using var catalog = catalogs["transaction-test"];
        using var otherCatalog = catalogs.CreateTemporary();
        using var cancellation = new CancellationTokenSource();
        var query = catalog.Items.Where(item => item.Id == "new");
        var history = container.Resolve<IActionLogCollection>();
        var actions = history.Where(action => action.ItemId == "new" && action.PluginId == "catalog-test");
        var cleanupFailure = new InvalidOperationException("Cleanup failed.");

        var transaction = catalog.Items.InTransactionAsync(async token =>
        {
            await Task.Yield();
            await catalog.Items.UpsertAsync(new CatalogItem("new", "New", CatalogItemKind.File), token);
            catalog.Properties["test.label"] = "Updated";
            await catalog.SaveAsync(token);

            Assert.Equal("New", Assert.Single(query).Name);
            Assert.Throws<InvalidOperationException>(() => otherCatalog.Items.Count());
            if (!commit) cancellation.Cancel();
            return query.Count();
        }, async () =>
        {
            await Task.Yield();
            Assert.Empty(query);
            Assert.False(catalog.Properties.ContainsKey("test.label"));
            throw cleanupFailure;
        }, cancellation.Token);

        if (commit)
        {
            Assert.Equal(1, await transaction.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal("Updated", catalog.Properties["test.label"]);
            Assert.Equal(ActionLogOperation.Created, Assert.Single(await actions.ToListAsync()).Operation);
            catalog.Dispose();
            using var reopened = catalogs["transaction-test"];
            Assert.Single(reopened.Items);
            Assert.Equal("Updated", reopened.Properties["test.label"]);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<AggregateException>(() =>
                transaction.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.IsAssignableFrom<OperationCanceledException>(failure.InnerExceptions[0]);
            Assert.Same(cleanupFailure, failure.InnerExceptions[1]);
            Assert.Empty(query);
            Assert.Empty(await actions.ToListAsync());
        }
    }

    [Fact]
    public async Task NamedCatalogsKeepTheirDataAndTemporaryCatalogsAreDeletedOnDisposal()
    {
        using var sandbox = new AppDataSandbox();
        using var container = new Container();
        HostDatabaseSetup.RegisterServices(container);
        var databases = container.Resolve<DatabaseManager>();
        var application = container.Resolve<RepositoryManager>().For<CatalogDocument>();
        application.Save("same", new CatalogDocument { Id = "same", Name = "Application", Size = 24 });
        var state = new OpenCatalogState();
        state.Attach((CatalogDocumentRepository)application);
        using var host = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: databases);
        var service = host.ForPlugin("catalog-test");
        using var active = service.Active;
        using (var first = service["5241545"])
        using (var second = service["52415A9"])
        {
            await first.Items.ReplaceAsync(new[] { new CatalogItem("same", "First", CatalogItemKind.File) { Size = 1 } }.ToAsyncEnumerable());
            await second.Items.ReplaceAsync(new[] { new CatalogItem("same", "Second", CatalogItemKind.File) { Size = 2 } }.ToAsyncEnumerable());

            Assert.Equal("First", (await first.Items.FindByIdAsync("same"))!.Name);
            Assert.Equal("Second", (await second.Items.FindByIdAsync("same"))!.Name);
            Assert.Equal("Application", (await active.Items.FindByIdAsync("same"))!.Name);
            Assert.Single(first.Items);
            Assert.Equal([2L], await second.Items.Select(entry => entry.Size).ToListAsync());
            Assert.NotNull(databases.GetDatabase().GetCollection("5241545_catalog"));
            Assert.NotNull(databases.GetDatabase().GetCollection("52415A9_catalog"));
        }

        using (var reopened = service["5241545"])
        {
            Assert.Equal("First", (await reopened.Items.FindByIdAsync("same"))!.Name);
        }

        var temporary = service.CreateTemporary();
        var temporaryCollection = temporary.Id + "_catalog";
        await temporary.Items.ReplaceAsync(new[] { new CatalogItem("same", "Temporary", CatalogItemKind.File) }.ToAsyncEnumerable());
        var query = temporary.Items;
        temporary.Dispose();
        Assert.Null(databases.GetDatabase().GetCollection(temporaryCollection));
        Assert.Throws<ObjectDisposedException>(() => query.Count);
        Assert.Equal("Application", application.Get("same")!.Name);
    }

    [Fact]
    public async Task CatalogCollectionAndItemsPublishSuccessfulChanges()
    {
        using var sandbox = new AppDataSandbox();
        using var container = new Container();
        HostDatabaseSetup.RegisterServices(container);
        var databases = container.Resolve<DatabaseManager>();
        using var host = new CatalogServiceHost(new OpenCatalogState(), () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: databases);
        var catalogs = host.ForPlugin("catalog-test");
        var catalogChanges = new System.Collections.Generic.List<string>();
        catalogs.Changed += (_, model) => catalogChanges.Add(model.Id);
        using var catalog = catalogs.CreateTemporary();
        Assert.Equal(catalog.Id, Assert.Single(catalogChanges));
        var notifications = System.Threading.Channels.Channel.CreateUnbounded<CatalogItem>();
        catalog.Items.Changed += (_, item) => notifications.Writer.TryWrite(item);
        var item = new CatalogItem("item", "First", CatalogItemKind.File);
        await catalog.Items.ReplaceAsync(new[] { item }.ToAsyncEnumerable());
        Assert.Equal("First", (await notifications.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5))).Name);
        await catalog.Items.ReplaceAsync(new[] { item with { Name = "Updated" } }.ToAsyncEnumerable());
        Assert.Equal("Updated", (await notifications.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5))).Name);
        await catalog.Items.ReplaceAsync(Array.Empty<CatalogItem>().ToAsyncEnumerable());
        Assert.Equal("Updated", (await notifications.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5))).Name);
        catalog.Dispose();
        Assert.Equal([catalog.Id, catalog.Id], catalogChanges);
    }

    [Fact]
    public async Task CatalogItemsSupportIndexerAndCollectionMutations()
    {
        using var sandbox = new AppDataSandbox();
        using var container = new Container();
        HostDatabaseSetup.RegisterServices(container);
        var databases = container.Resolve<DatabaseManager>();
        var application = container.Resolve<RepositoryManager>().For<CatalogDocument>();
        var state = new OpenCatalogState();
        state.Attach((CatalogDocumentRepository)application);
        using var host = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: databases);
        using var catalog = host.ForPlugin("catalog-test")["collections"];

        catalog.Items["first"] = new CatalogItem("first", "First", CatalogItemKind.File) { Size = 1 };
        catalog.Items.Add(new CatalogItem("second", "Second", CatalogItemKind.File) { Size = 2 });
        Assert.Equal("First", catalog.Items["first"]?.Name);
        Assert.Collection(catalog.Items.OrderBy(item => item.Id),
            item => Assert.Equal("first", item.Id),
            item => Assert.Equal("second", item.Id));
        Assert.True(catalog.Items.Contains(new CatalogItem("second", "Other", CatalogItemKind.File)));

        catalog.Items["first"] = new CatalogItem("first", "Updated", CatalogItemKind.File) { Size = 3 };
        Assert.Equal("Updated", (await catalog.Items.FindByIdAsync("first"))!.Name);
        Assert.True(catalog.Items.Remove(new CatalogItem("second", "Other", CatalogItemKind.File)));
        Assert.False(catalog.Items.Remove(new CatalogItem("missing", "Missing", CatalogItemKind.File)));
        Assert.Null(catalog.Items["second"]);
        var history = container.Resolve<IActionLogCollection>();
        var firstActions = await history.Where(action => action.ItemId == "first" && action.PluginId == "catalog-test")
            .OrderBy(action => action.Date).ToListAsync();
        Assert.Equal(new[] { ActionLogOperation.Created, ActionLogOperation.Replaced }, firstActions.Select(action => action.Operation));
        Assert.All(firstActions, action => Assert.Equal("catalog-test", action.PluginId));
        var secondActions = await history.Where(action => action.ItemId == "second" && action.PluginId == "catalog-test")
            .OrderBy(action => action.Date).ToListAsync();
        Assert.Equal(new[] { ActionLogOperation.Created, ActionLogOperation.Deleted }, secondActions.Select(action => action.Operation));

        catalog.Items.Clear();
        Assert.Empty(await catalog.Items.GetAll().ToArrayAsync());
    }

    [Fact]
    public void ApplicationCatalogsInSharedProfileUseSeparateCollectionsAndWorkingState()
    {
        using var sandbox = new AppDataSandbox();
        using var first = new Container();
        using var second = new Container();
        HostDatabaseSetup.RegisterServices(first);
        HostDatabaseSetup.RegisterServices(second);
        var firstRepositories = first.Resolve<RepositoryManager>();
        var secondRepositories = second.Resolve<RepositoryManager>();
        var firstCatalog = firstRepositories.For<CatalogDocument>();
        var secondCatalog = secondRepositories.For<CatalogDocument>();
        Assert.NotEqual(firstCatalog.Collection.Name, secondCatalog.Collection.Name);
        Assert.Equal(firstCatalog.Collection.Database.Path, secondCatalog.Collection.Database.Path);
        firstCatalog.Save("same", new CatalogDocument { Id = "same", Name = "First" });
        secondCatalog.Save("same", new CatalogDocument { Id = "same", Name = "Second" });
        var firstProperties = (CatalogPropertiesDocumentRepository)firstRepositories.For<CatalogPropertiesDocument>();
        var secondProperties = (CatalogPropertiesDocumentRepository)secondRepositories.For<CatalogPropertiesDocument>();
        firstProperties.Replace(new SkyCD.Documents.Collections.PropertiesCollection { ["plugin.test"] = "First" });
        secondProperties.Replace(new SkyCD.Documents.Collections.PropertiesCollection { ["plugin.test"] = "Second" });
        firstRepositories.For<CatalogWorkingStateDocument>().Save(CatalogWorkingStateDocument.DocumentId,
            new CatalogWorkingStateDocument { LastOpenedCatalogPath = "first.scd" });
        secondRepositories.For<CatalogWorkingStateDocument>().Save(CatalogWorkingStateDocument.DocumentId,
            new CatalogWorkingStateDocument { LastOpenedCatalogPath = "second.scd" });

        Assert.Equal("First", firstCatalog.Get("same")!.Name);
        Assert.Equal("Second", secondCatalog.Get("same")!.Name);
        Assert.Equal("First", firstProperties.ReadProperties()["plugin.test"]);
        Assert.Equal("Second", secondProperties.ReadProperties()["plugin.test"]);
        Assert.Equal("first.scd", firstRepositories.For<CatalogWorkingStateDocument>().Get(CatalogWorkingStateDocument.DocumentId)!.LastOpenedCatalogPath);
        Assert.Equal("second.scd", secondRepositories.For<CatalogWorkingStateDocument>().Get(CatalogWorkingStateDocument.DocumentId)!.LastOpenedCatalogPath);
        Assert.Equal(firstRepositories.For<AppOptionsDocument>().Collection.Name, secondRepositories.For<AppOptionsDocument>().Collection.Name);
    }

    [Fact]
    public void FirstApplicationCatalogMigratesLegacyCollectionsOnlyOnce()
    {
        using var sandbox = new AppDataSandbox();
        using (var legacy = new DatabaseManager())
        {
            legacy.Connect("default", sandbox.DatabaseDirectory);
            var repositories = new RepositoryManager(legacy);
            repositories.For<CatalogDocument>().Save("legacy", new CatalogDocument { Id = "legacy", Name = "Original" });
            var options = ((AppOptionsDocumentRepository)repositories.For<AppOptionsDocument>()).GetOrCreateAppOptions();
            options.LastOpenedCatalogPath = "legacy.scd";
            repositories.For<AppOptionsDocument>().Save(AppOptionsDocument.DocumentId, options);
        }

        using (var container = new Container())
        {
            HostDatabaseSetup.RegisterServices(container);
            var repositories = container.Resolve<RepositoryManager>();
            Assert.Equal("Original", repositories.For<CatalogDocument>().Get("legacy")!.Name);
            Assert.Equal("legacy.scd", repositories.For<CatalogWorkingStateDocument>().Get(CatalogWorkingStateDocument.DocumentId)!.LastOpenedCatalogPath);
            repositories.For<CatalogDocument>().Save("legacy", new CatalogDocument { Id = "legacy", Name = "Edited" });
        }

        using var reopened = new Container();
        HostDatabaseSetup.RegisterServices(reopened);
        Assert.Equal("Edited", reopened.Resolve<RepositoryManager>().For<CatalogDocument>().Get("legacy")!.Name);
    }
}

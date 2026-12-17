using System;
using System.Linq;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.Core.DependencyInjection;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Extensions;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class IndependentCatalogTests
{
    [Fact]
    public async Task NamedCatalogsKeepTheirDataAndTemporaryCatalogsAreDeletedOnDisposal()
    {
        using var sandbox = new AppDataSandbox();
        using var container = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(container);
        var databases = container.Resolve<DatabaseManager>();
        var application = container.Resolve<RepositoryManager>().For<CatalogDocument>();
        application.Save("same", new CatalogDocument { Id = "same", Name = "Application", Size = 24 });
        var state = new OpenCatalogState();
        state.Attach((CatalogDocumentRepository)application);
        using var host = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: databases);
        var service = host.ForPlugin("catalog-test");
        using var active = service.GetCatalogRepository();
        using (var first = service.GetCatalogRepository("5241545"))
        using (var second = service.GetCatalogRepository("52415A9"))
        {
            await first.ReplaceDocumentsAsync(new[] { new CatalogRecord("same", "First", CatalogRecordKind.File) { Size = 1 } }.ToAsyncEnumerable());
            await second.ReplaceDocumentsAsync(new[] { new CatalogRecord("same", "Second", CatalogRecordKind.File) { Size = 2 } }.ToAsyncEnumerable());

            Assert.Equal("First", (await first.GetDocumentAsync("same"))!.Name);
            Assert.Equal("Second", (await second.GetDocumentAsync("same"))!.Name);
            Assert.Equal("Application", (await active.GetDocumentAsync("same"))!.Name);
            Assert.Equal(1, first.QueryDocuments().Count());
            Assert.Equal([2L], await second.QueryDocuments().Select(entry => entry.Size).ToListAsync());
            Assert.NotNull(databases.GetDatabase().GetCollection("5241545_catalog"));
            Assert.NotNull(databases.GetDatabase().GetCollection("52415A9_catalog"));
        }

        using (var reopened = service.GetCatalogRepository("5241545"))
        {
            Assert.Equal("First", (await reopened.GetDocumentAsync("same"))!.Name);
        }

        var temporary = service.CreateTemporaryCatalogRepository();
        var temporaryCollection = temporary.Id + "_catalog";
        await temporary.ReplaceDocumentsAsync(new[] { new CatalogRecord("same", "Temporary", CatalogRecordKind.File) }.ToAsyncEnumerable());
        var query = temporary.QueryDocuments();
        temporary.Dispose();
        Assert.Null(databases.GetDatabase().GetCollection(temporaryCollection));
        Assert.Throws<ObjectDisposedException>(() => query.Count());
        Assert.Equal("Application", application.Get("same")!.Name);
    }

    [Fact]
    public void ApplicationCatalogsInSharedProfileUseSeparateCollectionsAndWorkingState()
    {
        using var sandbox = new AppDataSandbox();
        using var first = new Container();
        using var second = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(first);
        new CouchbaseServiceRegistrator().RegisterServices(second);
        var firstRepositories = first.Resolve<RepositoryManager>();
        var secondRepositories = second.Resolve<RepositoryManager>();
        var firstCatalog = firstRepositories.For<CatalogDocument>();
        var secondCatalog = secondRepositories.For<CatalogDocument>();
        Assert.NotEqual(firstCatalog.Collection.Name, secondCatalog.Collection.Name);
        Assert.Equal(firstCatalog.Collection.Database.Path, secondCatalog.Collection.Database.Path);
        firstCatalog.Save("same", new CatalogDocument { Id = "same", Name = "First" });
        secondCatalog.Save("same", new CatalogDocument { Id = "same", Name = "Second" });
        firstRepositories.For<TagDocument>().Save("tag", new TagDocument { Id = "tag", Name = "First tag" });
        secondRepositories.For<TagDocument>().Save("tag", new TagDocument { Id = "tag", Name = "Second tag" });
        firstRepositories.For<LocationDocument>().Save("location", new LocationDocument { Id = "location", Name = "First location" });
        secondRepositories.For<LocationDocument>().Save("location", new LocationDocument { Id = "location", Name = "Second location" });
        firstRepositories.For<CatalogWorkingStateDocument>().Save(CatalogWorkingStateDocument.DocumentId,
            new CatalogWorkingStateDocument { LastOpenedCatalogPath = "first.scd" });
        secondRepositories.For<CatalogWorkingStateDocument>().Save(CatalogWorkingStateDocument.DocumentId,
            new CatalogWorkingStateDocument { LastOpenedCatalogPath = "second.scd" });

        Assert.Equal("First", firstCatalog.Get("same")!.Name);
        Assert.Equal("Second", secondCatalog.Get("same")!.Name);
        Assert.Equal("First tag", firstRepositories.For<TagDocument>().Get("tag")!.Name);
        Assert.Equal("Second tag", secondRepositories.For<TagDocument>().Get("tag")!.Name);
        Assert.Equal("First location", firstRepositories.For<LocationDocument>().Get("location")!.Name);
        Assert.Equal("Second location", secondRepositories.For<LocationDocument>().Get("location")!.Name);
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
            repositories.For<TagDocument>().Save("tag", new TagDocument { Id = "tag", Name = "Legacy tag" });
            var options = ((AppOptionsDocumentRepository)repositories.For<AppOptionsDocument>()).GetOrCreateAppOptions();
            options.LastOpenedCatalogPath = "legacy.scd";
            repositories.For<AppOptionsDocument>().Save(AppOptionsDocument.DocumentId, options);
        }

        using (var container = new Container())
        {
            new CouchbaseServiceRegistrator().RegisterServices(container);
            var repositories = container.Resolve<RepositoryManager>();
            Assert.Equal("Original", repositories.For<CatalogDocument>().Get("legacy")!.Name);
            Assert.Equal("Legacy tag", repositories.For<TagDocument>().Get("tag")!.Name);
            Assert.Equal("legacy.scd", repositories.For<CatalogWorkingStateDocument>().Get(CatalogWorkingStateDocument.DocumentId)!.LastOpenedCatalogPath);
            repositories.For<CatalogDocument>().Save("legacy", new CatalogDocument { Id = "legacy", Name = "Edited" });
        }

        using var reopened = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(reopened);
        Assert.Equal("Edited", reopened.Resolve<RepositoryManager>().For<CatalogDocument>().Get("legacy")!.Name);
    }
}

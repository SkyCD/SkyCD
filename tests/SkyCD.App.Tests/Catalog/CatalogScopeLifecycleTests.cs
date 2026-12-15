using SkyCD.Core.Catalog;
using SkyCD.Presentation.Catalog;
using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.TestFixtures;

namespace SkyCD.App.Tests;

public sealed class CatalogScopeLifecycleTests
{
    [Fact]
    public async Task OpeningDifferentCatalogClearsStaticCollectionsAndSavedSearches()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        using var database = databaseManager.Connect("default", workspace.CreateDirectory("state"));
        var collections = CreateCollectionsRepository(databaseManager);
        SeedCollections(collections);

        var result = await CatalogScopeLifecycle.LoadAndResetForDifferentCatalogAsync(
            () => Task.FromResult("loaded"),
            workspace.GetPath("catalog-a.json"),
            workspace.GetPath("catalog-b.json"),
            collections);

        Assert.Equal("loaded", result);
        Assert.Empty(collections.GetAll());
    }

    [Fact]
    public async Task ReopeningSameCatalogPreservesStaticCollectionsAndSavedSearches()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        using var database = databaseManager.Connect("default", workspace.CreateDirectory("state"));
        var collections = CreateCollectionsRepository(databaseManager);
        SeedCollections(collections);
        var catalogPath = workspace.GetPath("catalog.json");
        var relativePath = Path.GetRelativePath(Environment.CurrentDirectory, catalogPath);

        await CatalogScopeLifecycle.LoadAndResetForDifferentCatalogAsync(
            () => Task.FromResult(true), catalogPath, relativePath, collections);

        Assert.Equal(new[] { "search-a", "static-a" },
            collections.GetAll().Select(static collection => collection.Id).OrderBy(static id => id));
    }

    [Fact]
    public async Task FailedImportPreservesExistingCatalogScope()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        using var database = databaseManager.Connect("default", workspace.CreateDirectory("state"));
        var collections = CreateCollectionsRepository(databaseManager);
        SeedCollections(collections);

        var path = workspace.GetPath("incoming.ascd");
        var formats = new FileFormatManager([LegacyAscdReaderFixture.CreateReader()]);
        await formats.WriteCatalogFileAsync("legacy-ascd", path, System.Linq.AsyncEnumerable.Empty<SkyCD.SDK.Capabilities.Catalog.CatalogRecord>());
        var loader = new CatalogLoadService(formats);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            CatalogScopeLifecycle.LoadAndResetForDifferentCatalogAsync(
                () => loader.LoadAsync<object>(path,
                    (_, _) => throw new InvalidDataException("Synthetic import failure."),
                    new Progress<int>()),
                workspace.GetPath("current.json"), path, collections));

        Assert.Equal(new[] { "search-a", "static-a" },
            collections.GetAll().Select(static collection => collection.Id).OrderBy(static id => id));
    }

    private static VirtualCollectionDocumentRepository CreateCollectionsRepository(DatabaseManager databaseManager) =>
        Assert.IsType<VirtualCollectionDocumentRepository>(
            new RepositoryManager(databaseManager).For<VirtualCollectionDocument>());

    private static void SeedCollections(VirtualCollectionDocumentRepository collections)
    {
        collections.Save("static-a", new VirtualCollectionDocument
        {
            Id = "static-a",
            Name = "Static A",
            Kind = VirtualCollectionKind.Static,
            EntryIds = ["shared-id"]
        });
        collections.Save("search-a", new VirtualCollectionDocument
        {
            Id = "search-a",
            Name = "Search A",
            Kind = VirtualCollectionKind.Dynamic,
            SavedQueryJson = "{}"
        });
    }
}

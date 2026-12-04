using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.FileFormat.Json;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestSupport;
using Xunit;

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
            workspace.GetPath("catalog-a.skycd"),
            workspace.GetPath("catalog-b.skycd"),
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
        var catalogPath = workspace.GetPath("catalog.skycd");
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

        var path = workspace.GetPath("incoming.skycd");
        await File.WriteAllTextAsync(path,
            "{\"schemaVersion\":\"skycd.catalog.v1\",\"payload\":[]}");
        var loader = new CatalogLoadService(new FileFormatManager([new JsonCatalogPlugin()]));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            CatalogScopeLifecycle.LoadAndResetForDifferentCatalogAsync(
                () => loader.LoadAsync<object>(path,
                    (_, _) => throw new InvalidDataException("Synthetic import failure."),
                    new Progress<int>()),
                workspace.GetPath("current.skycd"), path, collections));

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

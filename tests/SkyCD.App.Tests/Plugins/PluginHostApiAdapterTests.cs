using System;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.Persistence;
using Couchbase.Lite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;

using SkyCD.Presentation.Catalog;
using SkyCD.TestSupport;
using Xunit;
using CblDatabase = Couchbase.Lite.Database;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.App.Tests;

public sealed class PluginHostApiAdapterTests
{
    [Fact]
    public async Task CatalogApiProjectsEntriesWithPathsKindsAndProperties()
    {
        using var workspace = new TestWorkspace();
        using var database = OpenDatabase(workspace.Root);
        var repository = OpenCatalog(database);
        repository.Save("library", new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder });
        repository.Save("movies", new CatalogDocument
        {
            Id = "movies",
            Name = "Movies",
            ParentId = "library",
            Type = CatalogDocumentType.Folder
        });
        repository.Save("matrix", new CatalogDocument
        {
            Id = "matrix",
            Name = "The Matrix",
            ParentId = "movies",
            Type = CatalogDocumentType.Media,
            Size = 42
        });
        var state = new OpenCatalogState { Path = "catalog.cd" };
        state.Attach(repository);
        var api = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, _) => { }).ForPlugin("skycd.read-test");

        using var boundRepository = api.Active;
        var entries = await boundRepository.Items.GetAll().ToArrayAsync();

        Assert.NotEmpty(boundRepository.Id);
        Assert.Equal(3, entries.Length);
        var movie = Assert.Single(entries, entry => entry.Id == "matrix");
        Assert.Equal("/Library/Movies/The Matrix", movie.Path);
        Assert.Equal(CatalogItemKind.Media, movie.Kind);
        Assert.Equal("movies", movie.ParentId);
        Assert.Equal(42, movie.Size);
        Assert.DoesNotContain(entries, entry => entry.Id == "missing");
    }

    private static CblDatabase OpenDatabase(string directory) =>
        new("adapters", new DatabaseConfiguration { Directory = directory });

    private static CatalogDocumentRepository OpenCatalog(CblDatabase database)
    {
        var collection = database.GetDefaultCollection();
        var repository = new CatalogDocumentRepository();
        repository.Initialize(typeof(CatalogDocument), collection.Name, collection);
        return repository;
    }
}

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Extensions;
using SkyCD.SDK.Services;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Models;

namespace SkyCD.App.Tests;

public sealed class CatalogDocumentQueryTests : IDisposable
{
    private readonly TestWorkspace workspace = new();
    private readonly DatabaseManager databaseManager = new();
    private readonly OpenCatalogState state = new();
    private readonly CatalogDocumentRepository repository;
    private readonly ICatalogService catalog;

    public CatalogDocumentQueryTests()
    {
        databaseManager.Connect("default", workspace.Root);
        repository = (CatalogDocumentRepository)new RepositoryManager(databaseManager).For<CatalogDocument>();
        state.Attach(repository);
        catalog = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, () => new System.Collections.Generic.HashSet<string> { "secret" })
            .ForPlugin("catalog-query-test");
    }

    [Fact]
    public async Task FiltersSortsAndPagesBeforeProjectingRecords()
    {
        const string folderName = "Photos";
        var parent = "folder";
        var minimumSize = 10;
        Save(parent, folderName);
        Save("a", "Two.jpg", parent, 30);
        Save("b", "One.jpg", parent, 20);
        Save("c", "Three.jpg", parent, 20);
        Save("d", "Tiny.jpg", parent, 5);
        Save("other", "Other.jpg", size: 50);

        var matching = catalog.GetCatalog().Items
            .Where(record => record.ParentId == parent && record.Size >= minimumSize && record.Name != "Other.jpg");
        var page = await matching.OrderByDescending(record => record.Size).ThenBy(record => record.Name)
            .Take(3).Skip(1).Take(1).ToListAsync();

        var result = Assert.Single(page);
        Assert.Equal("b", result.Id);
        Assert.Equal("/Photos/One.jpg", result.Path);
        Assert.Equal("visible", result.Properties["public"]);
        Assert.False(result.Properties.ContainsKey("secret"));
        Assert.Equal(["a", "b", "c"], (await matching.ToListAsync()).Select(record => record.Id));
    }

    [Fact]
    public async Task HandlesNullableFieldsAndParameterizedText()
    {
        const string name = "O'Reilly";
        Save("root", name);
        Save("child", name, "root");
        Save("lowercase", "o'reilly");

        var matches = await catalog.GetCatalog().Items
            .Where(record => !(record.ParentId != null) && record.Name == name)
            .ToListAsync();

        Assert.Equal("root", Assert.Single(matches).Id);
        Assert.Empty(await catalog.GetCatalog().Items.Take(0).ToListAsync());
        Assert.Empty(await catalog.GetCatalog().Items.Skip(3).ToListAsync());
    }

    [Fact]
    public async Task ComposesStandardLinqQueriesAndExecutesScalarResults()
    {
        Save("root", "Photos");
        Save("a", "One.jpg", "root", 10);
        Save("b", "Two.jpg", "root", 20);
        Save("c", "Three.jpg", "root", 30);
        var children = ChildrenOf(catalog.GetCatalog().Items, "root");

        var names = from record in children
                    where record.Size > 10
                    orderby record.Size descending
                    select record.Name;

        Assert.Equal(["Three.jpg", "Two.jpg"], await names.ToListAsync());
        Assert.Equal([10L, 20L, 30L], children.Select(record => record.Size).ToArray());
        Assert.Equal(2, children.Count(record => record.Size > 10));
        Assert.Equal(1L, children.Skip(2).Take(5).LongCount());
        Assert.False(children.Skip(3).Any());
        Assert.True(children.Skip(2).Any());
        Assert.Null(Assert.Single(catalog.GetCatalog().Items
            .Where(record => record.Id == "root").Select(record => record.ParentId).ToArray()));
        Assert.ThrowsAny<NotSupportedException>(() => children.GroupBy(record => record.Name).ToArray());
    }

    [Fact]
    public async Task QueriesEntryKindsAndPropertyPresenceInDatabase()
    {
        Save("file", "One.jpg");
        repository.Save("folder", new CatalogDocument
        {
            Id = "folder",
            Name = "Photos",
            Type = SkyCD.Documents.Enum.CatalogDocumentType.Folder
        });

        using var bound = catalog.GetCatalog();
        var query = bound.Items;
        Assert.Equal(1, query.Count(record => record.Kind == CatalogItemKind.File));
        Assert.Equal([CatalogItemKind.Folder], await query.Where(record => record.Id == "folder")
            .Select(record => record.Kind).ToListAsync());
        Assert.Equal(1, query.Count(record => record.Properties.ContainsKey("public")));
    }

    private static IQueryable<CatalogItem> ChildrenOf(IQueryable<CatalogItem> source, string parentId) =>
        source.Where(record => record.ParentId == parentId);

    [Fact]
    public async Task RejectsUnsupportedQueriesAndHonorsCancellation()
    {
        await Assert.ThrowsAnyAsync<NotSupportedException>(async () =>
            await catalog.GetCatalog().Items.Where(record => record.Path == "/Photos").ToListAsync());
        Assert.ThrowsAny<NotSupportedException>(() => catalog.GetCatalog().Items.Take(1).OrderBy(record => record.Name).ToArray());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await catalog.GetCatalog().Items.ToListAsync(new CancellationToken(canceled: true)));

        state.Attach(null);
        Assert.Empty(await catalog.GetCatalog().Items.ToListAsync());
    }

    [Fact]
    public async Task AsyncEnumerationUsesOneSnapshotAndHonorsCancellation()
    {
        Save("a", "One.jpg");
        Save("b", "Two.jpg");
        var query = catalog.GetCatalog().Items.OrderBy(record => record.Id).ToAsyncEnumerable();
        await using var results = query.GetAsyncEnumerator();

        Assert.True(await results.MoveNextAsync());
        Assert.Equal("One.jpg", results.Current.Name);
        Save("b", "Updated.jpg");
        Assert.True(await results.MoveNextAsync());
        Assert.Equal("Two.jpg", results.Current.Name);
        Assert.False(await results.MoveNextAsync());

        await using var canceled = query.GetAsyncEnumerator(new CancellationToken(canceled: true));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await canceled.MoveNextAsync());
    }

    [Fact]
    public async Task CapturedSnapshotHonorsCancellationDuringEnumeration()
    {
        Save("root", "Photos");
        using var cancellation = new CancellationTokenSource();
        var snapshot = catalog.GetCatalog().Items.GetAll(cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await snapshot.ToArrayAsync());
    }

    private void Save(string id, string name, string? parentId = null, long size = 0) =>
        repository.Save(id, new CatalogDocument
        {
            Id = id,
            Name = name,
            ParentId = parentId,
            Size = size,
            Properties = { ["public"] = "visible", ["secret"] = "hidden" }
        });

    public void Dispose()
    {
        databaseManager.Dispose();
        workspace.Dispose();
    }
}

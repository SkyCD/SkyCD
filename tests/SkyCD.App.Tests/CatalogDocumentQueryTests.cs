using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Services;
using SkyCD.TestSupport;
using Xunit;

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

        var matching = catalog.QueryDocuments()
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

        var matches = await catalog.QueryDocuments()
            .Where(record => !(record.ParentId != null) && record.Name == name)
            .ToListAsync();

        Assert.Equal("root", Assert.Single(matches).Id);
        Assert.Empty(await catalog.QueryDocuments().Take(0).ToListAsync());
        Assert.Empty(await catalog.QueryDocuments().Skip(3).ToListAsync());
    }

    [Fact]
    public async Task RejectsUnsupportedQueriesAndHonorsCancellation()
    {
        await Assert.ThrowsAnyAsync<NotSupportedException>(async () =>
            await catalog.QueryDocuments().Where(record => record.Path == "/Photos").ToListAsync());
        Assert.ThrowsAny<NotSupportedException>(() => catalog.QueryDocuments().Take(1).OrderBy(record => record.Name));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await catalog.QueryDocuments().ToListAsync(new CancellationToken(canceled: true)));

        state.Attach(null);
        Assert.Empty(await catalog.QueryDocuments().ToListAsync());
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

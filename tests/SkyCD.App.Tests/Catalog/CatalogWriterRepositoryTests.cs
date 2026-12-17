using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Extensions;
using SkyCD.SDK.Services;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CatalogWriterRepositoryTests : IDisposable
{
    private readonly TestWorkspace workspace = new();
    private readonly DatabaseManager databaseManager = new();
    private readonly OpenCatalogState state = new();
    private readonly CatalogDocumentRepository repository;
    private readonly CatalogServiceHost host;

    public CatalogWriterRepositoryTests()
    {
        databaseManager.Connect("default", workspace.Root);
        repository = (CatalogDocumentRepository)new RepositoryManager(databaseManager).For<CatalogDocument>();
        state.Attach(repository);
        host = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, () => new HashSet<string> { "secret" });
    }

    [Fact]
    public async Task CountAndProjectionDoNotHydrateCatalogRecords()
    {
        Save("root", "Photos");
        Save("a", "One.jpg", "root", 10);
        Save("b", "Two.jpg", "root", 20);
        Save("c", "Three.jpg", "root", 30);
        Save("other", "Other.jpg", size: 50);
        var writer = new ProjectionWriter();
        var formats = new FileFormatManager([writer]);
        var catalog = host.OpenReadOnlyRepository();

        var full = workspace.GetPath("full.proj");
        var part = workspace.GetPath("part.proj");
        await formats.WriteCatalogFileAsync("projection", full, catalog);
        await formats.WriteCatalogFileAsync("projection", part, new ScopedCatalog(catalog, "root"));

        Assert.Equal(["One.jpg", "Other.jpg", "Photos", "Three.jpg", "Two.jpg"], File.ReadAllLines(full));
        Assert.Equal(["One.jpg", "Three.jpg", "Two.jpg"], File.ReadAllLines(part));
        Assert.Equal(0, host.DocumentHydrations);
        Assert.Empty(await formats.AssessDataLossAsync("projection", "part.proj", new ScopedCatalog(catalog, "root"),
            [], CancellationToken.None));
        Assert.Equal(3, writer.LastCount);
        Assert.Equal(0, host.DocumentHydrations);
        Assert.ThrowsAny<NotSupportedException>(() => catalog.QueryDocuments().GroupBy(record => record.Name).ToArray());
    }

    [Fact]
    public async Task FullReadUsesTheSameSnapshotAsTheStoreQuery()
    {
        Save("b", "Two.jpg");
        Save("a", "One.jpg");
        var catalog = host.OpenReadOnlyRepository(new Dictionary<string, object?> { ["tags"] = "kept" });

        var ids = new List<string>();
        await foreach (var record in catalog.ReadDocumentsAsync())
        {
            ids.Add(record.Id);
            Assert.Equal("visible", record.Properties["public"]);
            Assert.False(record.Properties.ContainsKey("secret"));
        }

        Assert.Equal(1, host.DocumentHydrations);
        Assert.Equal(["a", "b"], ids.Order());
        Assert.Equal("kept", catalog.Metadata!["tags"]);
        Assert.False(catalog.IsTemporary);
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

    private sealed class ScopedCatalog(IReadOnlyCatalogRepository inner, string parentId) : IReadOnlyCatalogRepository
    {
        public string? CatalogPath => inner.CatalogPath;
        public bool IsTemporary => true;
        public IReadOnlyDictionary<string, object?>? Metadata => inner.Metadata;

        public IQueryable<CatalogRecord> QueryDocuments() =>
            inner.QueryDocuments().Where(record => record.ParentId == parentId);

        public IAsyncEnumerable<CatalogRecord> ReadDocumentsAsync(CancellationToken cancellationToken = default) =>
            QueryDocuments().ToAsyncEnumerable();
    }

    private sealed class ProjectionWriter : IFileWriter
    {
        public int LastCount { get; private set; }

        public FileFormatDescriptor SupportedFormat =>
            new("projection", "Projection", [".proj"], ["application/octet-stream"], false, true);

        public Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
            IReadOnlyCatalogRepository catalog, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastCount = catalog.QueryDocuments().Count();
            return Task.FromResult<IReadOnlyList<FileFormatDataLossItem>>([]);
        }

        public async Task<long> WriteAsync(string destinationPath, IReadOnlyCatalogRepository catalog,
            CancellationToken cancellationToken = default)
        {
            var names = catalog.QueryDocuments().OrderBy(record => record.Name).Select(record => record.Name).ToArray();
            await File.WriteAllLinesAsync(destinationPath, names, cancellationToken);
            return new FileInfo(destinationPath).Length;
        }

        public Task<long> WriteAsync(string destinationPath, IAsyncEnumerable<CatalogRecord> records,
            IReadOnlyDictionary<string, object?>? metadata = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(0L);
    }
}

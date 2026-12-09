using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.App.PluginHost;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.FileFormat.Json.Export;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CatalogSaveHostApiTests
{
    [Fact]
    public async Task WritesKeepSliceOrderAndRefreshMetadataWhenTheCatalogSnapshotChanges()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        using var database = databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var repository = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        repository.Save("first", new CatalogDocument { Id = "first", Name = "First", Status = "original" });
        repository.Save("second", new CatalogDocument { Id = "second", Name = "Second", Status = "unchanged" });
        var openCatalog = new OpenCatalogState();
        openCatalog.Attach(repository);
        var entries = CatalogEntryProjection.ProjectAll(openCatalog.Repository!.GetAll());
        var first = Assert.Single(entries, entry => entry.Id == "first");
        var second = Assert.Single(entries, entry => entry.Id == "second");
        var formats = new FileFormatManager([new JsonCatalogPlugin()]);
        var saveHost = new CatalogSaveHostApi(repositories, openCatalog, static () => throw new InvalidOperationException("Plugin discovery is outside this test."), () => formats);
        const string formatId = "skycd-json";
        const string filename = "part.json";

        await using var target = new MemoryStream();
        await saveHost.WriteAsync(formatId, filename, target, [second, first], []);
        target.Position = 0;
        using var measured = await JsonDocument.ParseAsync(target);
        var rows = measured.RootElement.GetProperty("payload");
        Assert.Equal(["second", "first"], rows.EnumerateArray().Select(row => row.GetProperty("id").GetString()));
        Assert.Equal("original", rows[1].GetProperty("status").GetString());

        repository.Save("first", new CatalogDocument { Id = "first", Name = "First", Status = "updated" });

        var path = workspace.GetPath(filename);
        await saveHost.WriteFileAsync(formatId, path, [first], []);
        await using var file = File.OpenRead(path);
        using var written = await JsonDocument.ParseAsync(file);
        var writtenRow = Assert.Single(written.RootElement.GetProperty("payload").EnumerateArray());
        Assert.Equal("first", writtenRow.GetProperty("id").GetString());
        Assert.Equal("updated", writtenRow.GetProperty("status").GetString());

        await Assert.ThrowsAsync<CatalogSaveSourceChangedException>(() =>
            saveHost.WriteAsync(formatId, filename, new MemoryStream(), [first with { Id = "missing" }], []));

        await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var concurrentTarget = new MemoryStream();
            await saveHost.WriteAsync(formatId, filename, concurrentTarget, [second, first], []);
            concurrentTarget.Position = 0;
            using var concurrent = await JsonDocument.ParseAsync(concurrentTarget);
            var concurrentRows = concurrent.RootElement.GetProperty("payload");
            Assert.Equal(["second", "first"],
                concurrentRows.EnumerateArray().Select(row => row.GetProperty("id").GetString()));
            Assert.Equal("updated", concurrentRows[1].GetProperty("status").GetString());
        }));

        openCatalog.Attach(null);
        await Assert.ThrowsAsync<CatalogSaveSourceChangedException>(() =>
            saveHost.WriteAsync(formatId, filename, target, [first], []));
    }
}

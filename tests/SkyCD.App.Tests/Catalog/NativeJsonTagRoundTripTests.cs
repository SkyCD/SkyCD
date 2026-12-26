using SkyCD.Core.Catalog.FileFormats;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Writing;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.SDK.FileFormats.DataLoss;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestFixtures;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class NativeJsonTagRoundTripTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CatalogTagsRoundTripWithoutPlugin(bool ascd)
    {
        using var workspace = new TestWorkspace();
        using var sourceManager = new DatabaseManager();
        using var sourceDatabase = sourceManager.Connect("default", workspace.GetPath("source-profile"));
        var sourceRepositories = new RepositoryManager(sourceManager);
        var sourceCatalog = Assert.IsType<CatalogDocumentRepository>(sourceRepositories.For<CatalogDocument>());
        var sourceProperties = Assert.IsType<CatalogPropertiesDocumentRepository>(sourceRepositories.For<CatalogPropertiesDocument>());
        using var source = JsonDocument.Parse("""
            {"nodes":[{"id":"track-1","kind":"file","name":"Track","properties":{"skycd.catalog_tag_ids":["tag-favorites"],"skycd.tags":"metadata"}}],"skycd.tag_definitions":[{"id":"tag-favorites","name":"Favorites VALUES (2026)"}]}
            """);
        CatalogImport.ReplaceContents(sourceRepositories, source.RootElement, "skycd-json", () => { });
        AssertTags(sourceCatalog, sourceProperties);

        var target = workspace.GetPath(ascd ? "catalog.ascd" : "catalog.json");
        var formatId = ascd ? "advanced-skycd" : "skycd-json";
        var formats = new FileFormatManager([new NativeJsonExportFixture(), LegacyAscdReaderFixture.CreateReader()]);
        var save = new CatalogSaveService(formats);
        if (ascd)
        {
            Assert.True(await save.SaveAsync(target, sourceCatalog.GetAll(), new FileFormatDataLossCollection(), _ => Task.FromResult(true),
                catalogProperties: sourceProperties.ReadProperties()));
        }
        else
        {
            await save.ExportAsync(target, formatId, sourceCatalog.GetAll(), new FileFormatDataLossCollection(), catalogProperties: sourceProperties.ReadProperties());
        }

        await using var stream = File.OpenRead(target);
        object? payload = ascd
            ? await CatalogFileImport.ReadAsync(await formats.ReadCatalog(target, formatId), CancellationToken.None)
            : await CatalogImportTests.ReadExportedJsonPayloadAsync(stream);
        using var freshManager = new DatabaseManager();
        using var freshDatabase = freshManager.Connect("default", workspace.GetPath("fresh-profile"));
        var freshRepositories = new RepositoryManager(freshManager);
        CatalogImport.ReplaceContents(freshRepositories, payload, formatId, () => { });
        AssertTags((CatalogDocumentRepository)freshRepositories.For<CatalogDocument>(),
            (CatalogPropertiesDocumentRepository)freshRepositories.For<CatalogPropertiesDocument>());
    }

    private static void AssertTags(CatalogDocumentRepository items, CatalogPropertiesDocumentRepository properties)
    {
        var tag = Assert.IsType<Dictionary<string, object?>>(Assert.Single(Assert.IsAssignableFrom<IEnumerable<object?>>(
            CatalogItemProjection.NormalizeStorageContainers(properties.ReadProperties()["skycd.tag_definitions"], 0))));
        Assert.Equal("tag-favorites", tag["id"]);
        Assert.Equal("Favorites VALUES (2026)", tag["name"]);
        var item = Assert.Single(items.GetAll());
        Assert.Equal("tag-favorites", Assert.Single(Assert.IsAssignableFrom<IEnumerable<object?>>(item.Properties["skycd.catalog_tag_ids"])));
        Assert.Equal("metadata", item.Properties["skycd.tags"]);
        Assert.False(item.Properties.ContainsKey("Tags"));
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog;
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
    public async Task LegacyTagsAreMigratedAndRoundTripWithoutPlugin(bool ascd)
    {
        using var workspace = new TestWorkspace();
        using var sourceManager = new DatabaseManager();
        using var sourceDatabase = sourceManager.Connect("default", workspace.GetPath("source-profile"));
        var sourceRepositories = new RepositoryManager(sourceManager);
        var sourceCatalog = Assert.IsType<CatalogDocumentRepository>(sourceRepositories.For<CatalogDocument>());
        var sourceProperties = Assert.IsType<CatalogPropertiesDocumentRepository>(sourceRepositories.For<CatalogPropertiesDocument>());
        using var legacy = JsonDocument.Parse("""
            {"nodes":[{"id":"track-1","kind":"file","name":"Track","properties":{"Tags":["tag-favorites"],"skycd.tags":"metadata"}}],"tagDefinitions":[{"id":"tag-favorites","name":"Favorites VALUES (2026)"}]}
            """);
        CatalogImport.ReplaceContents(sourceRepositories, legacy.RootElement, "skycd-json", () => { });
        AssertTags(sourceCatalog, sourceProperties);

        var target = workspace.GetPath(ascd ? "catalog.ascd" : "catalog.json");
        var formatId = ascd ? "advanced-skycd" : "skycd-json";
        var formats = new FileFormatManager([new NativeJsonExportFixture(), LegacyAscdReaderFixture.CreateReader()]);
        var save = new CatalogSaveService(formats);
        if (ascd)
        {
            Assert.True(await save.SaveAsync(target, sourceCatalog.GetAll(), [], _ => Task.FromResult(true),
                catalogProperties: sourceProperties.ReadProperties()));
        }
        else
        {
            await save.ExportAsync(target, formatId, sourceCatalog.GetAll(), [], catalogProperties: sourceProperties.ReadProperties());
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

    [Fact]
    public void WorkingCatalogMigrationRetainsDefinitionsAssignmentsAndMetadata()
    {
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var database = manager.Connect("default", workspace.GetPath("profile"));
        var repositories = new RepositoryManager(manager);
        var items = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        var properties = (CatalogPropertiesDocumentRepository)repositories.For<CatalogPropertiesDocument>();
        var tags = (LegacyTagDocumentRepository)repositories.For<TagDocument>();
        tags.Save("tag-favorites", new TagDocument { Id = "tag-favorites", Name = "Favorites VALUES (2026)" });
        items.Save("track-1", new CatalogDocument
        {
            Id = "track-1",
            Name = "Track",
            Properties = new PropertiesCollection
            {
                ["Tags"] = new List<string> { "tag-favorites" },
                ["skycd.tags"] = "metadata"
            }
        });
        LegacyCatalogTagMigration.MigrateWorkingCatalog(items, properties);
        LegacyCatalogTagMigration.MigrateWorkingCatalog(items, properties);
        AssertTags(items, properties);
        Assert.Empty(tags.GetAll());
    }

    [Fact]
    public void MigrationCombinesDefinitionsByIdWhenBothRepresentationsExist()
    {
        var properties = new PropertiesCollection
        {
            [LegacyCatalogTagMigration.DefinitionsKey] = new List<object?>
            {
                new Dictionary<string, object?> { ["id"] = "same", ["name"] = "Renamed" }
            },
            [LegacyCatalogTagMigration.LegacyDefinitionsKey] = new List<object?>
            {
                new Dictionary<string, object?> { ["id"] = "same", ["name"] = "Old" },
                new Dictionary<string, object?> { ["id"] = "second", ["name"] = "Second" }
            }
        };
        LegacyCatalogTagMigration.MigrateImported(properties, []);
        var definitions = Assert.IsAssignableFrom<IEnumerable<object?>>(properties[LegacyCatalogTagMigration.DefinitionsKey]);
        var byId = definitions.Cast<IReadOnlyDictionary<string, object?>>().ToDictionary(item => (string)item["id"]!);
        Assert.Equal(2, byId.Count);
        Assert.Equal("Renamed", byId["same"]["name"]);
        Assert.Equal("Second", byId["second"]["name"]);
        Assert.False(properties.ContainsKey(LegacyCatalogTagMigration.LegacyDefinitionsKey));
    }

    private static void AssertTags(CatalogDocumentRepository items, CatalogPropertiesDocumentRepository properties)
    {
        var tag = Assert.IsType<Dictionary<string, object?>>(Assert.Single(Assert.IsAssignableFrom<IEnumerable<object?>>(
            CatalogItemProjection.NormalizeStorageContainers(properties.ReadProperties()[LegacyCatalogTagMigration.DefinitionsKey], 0))));
        Assert.Equal("tag-favorites", tag["id"]);
        Assert.Equal("Favorites VALUES (2026)", tag["name"]);
        var item = Assert.Single(items.GetAll());
        Assert.Equal("tag-favorites", Assert.Single(Assert.IsAssignableFrom<IEnumerable<object?>>(item.Properties[LegacyCatalogTagMigration.AssignmentsKey])));
        Assert.Equal("metadata", item.Properties["skycd.tags"]);
        Assert.False(item.Properties.ContainsKey("Tags"));
    }
}

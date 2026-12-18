using SkyCD.Core.Catalog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.App;
using SkyCD.App.Views;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Tags;
using SkyCD.Presentation.Catalog;
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.FileFormat.Csv.Export;
#endif
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.FileFormat.LegacySkyCD;
#endif
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestSupport;
using SkyCD.SDK.Capabilities.FileFormats;
using Xunit;
using SkyCD.TestFixtures;

namespace SkyCD.App.Tests;

public sealed class NativeJsonTagRoundTripTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CatalogMetadata_PreservesTagDefinitionsAndAssignments(bool ascd)
    {
        using var workspace = new TestWorkspace();
        var sourcePath = workspace.GetPath("source-profile");
        using var sourceManager = new DatabaseManager();
        using var sourceDatabase = sourceManager.Connect("default", sourcePath);
        var sourceRepositories = new RepositoryManager(sourceManager);
        var sourceCatalog = Assert.IsType<CatalogDocumentRepository>(sourceRepositories.For<CatalogDocument>());
        var sourceTags = Assert.IsType<TagDocumentRepository>(sourceRepositories.For<TagDocument>());
        sourceCatalog.Save("track-1", new CatalogDocument
        {
            Id = "track-1",
            Name = "Track",
            Type = CatalogDocumentType.Media,
            Properties = new PropertiesCollection { ["Tags"] = new List<string> { "tag-favorites" } }
        });
        var tag = new TagDocument { Id = "tag-favorites", Name = "Favorites VALUES (2026)" };
        sourceTags.Save(tag.Id, tag);

        var target = workspace.GetPath(ascd ? "catalog.ascd" : "catalog.json");
        var formatId = ascd ? "legacy-ascd" : "skycd-json";
        var formats = new FileFormatManager([new NativeJsonExportFixture(), LegacyAscdReaderFixture.CreateReader()]);
        var save = new CatalogSaveService(formats);
        var tagScope = Assert.Single(CatalogScopeDataService.Collect([], [], sourceTags.GetOrdered(), [], []));
        if (ascd)
        {
            Assert.True(await save.SaveAsync(target, sourceCatalog.GetAll(), [tagScope],
                _ => Task.FromResult(false), tagDefinitions: sourceTags.GetOrdered()));

        }
        else
        {
            await save.ExportAsync(target, formatId, sourceCatalog.GetAll(), [tagScope],
                tagDefinitions: sourceTags.GetOrdered());
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(target));
            var exported = json.RootElement.GetProperty("payload");
            Assert.Equal(1, exported.GetProperty("nodes").GetArrayLength());
            Assert.Equal("tag-favorites", exported.GetProperty("tagDefinitions")[0].GetProperty("id").GetString());
        }

        await using var stream = File.OpenRead(target);
        object? payload = ascd
            ? await CatalogFileImport.ReadAsync(formats.ReadCatalog(target, formatId), System.Threading.CancellationToken.None)
            : await CatalogImportTests.ReadExportedJsonPayloadAsync(stream);
        var loaded = (Entries: ExtractEntries(payload), Tags: ExtractTags(payload));

        var freshPath = workspace.GetPath("fresh-profile");
        using var freshManager = new DatabaseManager();
        using var freshDatabase = freshManager.Connect("default", freshPath);
        var freshRepositories = new RepositoryManager(freshManager);
        var freshCatalog = Assert.IsType<CatalogDocumentRepository>(freshRepositories.For<CatalogDocument>());
        var freshTags = Assert.IsType<TagDocumentRepository>(freshRepositories.For<TagDocument>());
        freshTags.Save("tag-stale", new TagDocument { Id = "tag-stale", Name = "Stale" });
        DatabaseGate.InBatch(freshDatabase, () =>
        {
            foreach (var entry in loaded.Entries)
            {
                freshCatalog.Save(entry.Id, entry);
            }
            CatalogTagDefinitionRestoreService.Replace(freshTags, loaded.Tags);
        });

        var service = new CatalogTagService(freshCatalog, freshTags);
        Assert.Equal(tag.Name, Assert.Single(service.GetTags()).Name);
        Assert.Null(freshTags.Get("tag-stale"));
        Assert.Equal([tag.Id], service.GetEntryTagIds("track-1"));
    }

    [Fact]
    public void SerializedTagTextDoesNotAssignTags()
    {
        var entry = new CatalogDocument
        {
            Properties = new PropertiesCollection { ["Tags"] = "[\"tag-favorites\"]" }
        };

        Assert.Empty(CatalogTagStorage.ReadTagIds(entry));
    }

#if MARKETPLACE_CONFORMANCE
    [Fact]
    public async Task SaveToUnsupportedFormat_ReportsTagDefinitionsAsLoss()
    {
        using var workspace = new TestWorkspace();
        var tag = new TagDocument { Id = "tag-favorites", Name = "Favorites" };
        var scope = Assert.Single(CatalogScopeDataService.Collect([], [], [tag], [], []));
        CatalogSavePreview? preview = null;
        var service = new CatalogSaveService(new FileFormatManager([new LegacyScdPlugin()]));

        await service.SaveAsync(workspace.GetPath("catalog.scd"), [], [scope], candidate =>
        {
            preview = candidate;
            return Task.FromResult(true);
        }, selectedFormatId: "legacy-scd", tagDefinitions: [tag]);

        Assert.Contains(preview!.Items, item => item.Category == "tags" && item.Name == "tagDefinitions");
    }
#endif

    private static IReadOnlyList<CatalogDocument> ExtractEntries(object? payload) =>
        (IReadOnlyList<CatalogDocument>)InvokeImporter("ExtractCatalogEntries", payload);

    private static IReadOnlyList<TagDocument> ExtractTags(object? payload) =>
        (IReadOnlyList<TagDocument>)InvokeImporter("ExtractTagDefinitions", payload);

    private static object InvokeImporter(string methodName, object? payload) =>
        typeof(CatalogImport).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [payload])!;
}

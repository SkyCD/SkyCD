using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.App;
using SkyCD.App.Views;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Tags;
using SkyCD.Presentation.Catalog;
using SkyCD.Plugin.FileFormat.Csv;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.FileFormat.Json;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestSupport;
using SkyCD.SDK.Capabilities.FileFormats;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class NativeJsonTagRoundTripTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task JsonExportAndExplicitRead_PreservesTagDefinitionsAndAssignments(bool legacyStringArray)
    {
        using var workspace = new TestWorkspace();
        var sourcePath = workspace.GetPath("source-profile");
        using var sourceManager = new DatabaseManager();
        using var sourceDatabase = sourceManager.Connect("default", sourcePath);
        var sourceRepositories = new RepositoryManager(sourceManager);
        var sourceCatalog = Assert.IsType<CatalogDocumentRepository>(sourceRepositories.For<CatalogDocument>());
        var sourceTags = Assert.IsType<TagDocumentRepository>(sourceRepositories.For<TagDocument>());
        object assigned = legacyStringArray ? "[\"tag-favorites\"]" : new List<string> { "tag-favorites" };
        sourceCatalog.Save("track-1", new CatalogDocument
        {
            Id = "track-1",
            Name = "Track",
            Type = CatalogDocumentType.Media,
            Properties = new PropertiesCollection { ["Tags"] = assigned }
        });
        var tag = new TagDocument { Id = "tag-favorites", Name = "Favorites" };
        sourceTags.Save(tag.Id, tag);

        var target = workspace.GetPath("catalog.json");
        var formats = new FileFormatManager([new JsonCatalogPlugin()]);
        var tagScope = Assert.Single(CatalogScopeDataService.Collect([], [], sourceTags.GetOrdered(), [], [], []));
        await new CatalogSaveService(formats).ExportAsync(target, "skycd-json", sourceCatalog.GetAll(), [tagScope],
            tagDefinitions: sourceTags.GetOrdered());
        using (var json = JsonDocument.Parse(await File.ReadAllTextAsync(target)))
        {
            var payload = json.RootElement.GetProperty("payload");
            Assert.Equal(1, payload.GetProperty("nodes").GetArrayLength());
            Assert.Equal("tag-favorites", payload.GetProperty("tagDefinitions")[0].GetProperty("id").GetString());
        }

        await using var stream = File.OpenRead(target);
        var read = await formats.ReadAsync(new FileFormatReadRequest { FormatId = "skycd-json", Source = stream });
        var loaded = (Entries: ExtractEntries(read.Payload), Tags: ExtractTags(read.Payload));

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
        Assert.Equal("Favorites", Assert.Single(service.GetTags()).Name);
        Assert.Null(freshTags.Get("tag-stale"));
        Assert.Equal([tag.Id], service.GetEntryTagIds("track-1"));
    }

    [Fact]
    public async Task SaveToUnsupportedFormat_ReportsTagDefinitionsAsLoss()
    {
        using var workspace = new TestWorkspace();
        var tag = new TagDocument { Id = "tag-favorites", Name = "Favorites" };
        var scope = Assert.Single(CatalogScopeDataService.Collect([], [], [tag], [], [], []));
        CatalogSavePreview? preview = null;
        var service = new CatalogSaveService(new FileFormatManager([new LegacyAscdPlugin()]));

        await service.SaveAsync(workspace.GetPath("catalog.ascd"), [], [scope], candidate =>
        {
            preview = candidate;
            return Task.FromResult(true);
        }, selectedFormatId: "legacy-ascd", tagDefinitions: [tag]);

        Assert.Contains(preview!.Items, item => item.Category == "tags" && item.Name == "tagDefinitions");
    }

    private static IReadOnlyList<CatalogDocument> ExtractEntries(object? payload) =>
        (IReadOnlyList<CatalogDocument>)InvokeImporter("ExtractCatalogEntries", payload);

    private static IReadOnlyList<TagDocument> ExtractTags(object? payload) =>
        (IReadOnlyList<TagDocument>)InvokeImporter("ExtractTagDefinitions", payload);

    private static object InvokeImporter(string methodName, object? payload) =>
        typeof(MainWindow).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [payload])!;
}

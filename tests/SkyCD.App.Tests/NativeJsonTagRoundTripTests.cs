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
using SkyCD.Plugin.FileFormat.Csv.Export;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.FileFormat.Json.Export;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestSupport;
using SkyCD.SDK.Capabilities.FileFormats;
using Xunit;

namespace SkyCD.App.Tests;

[Trait("HostPlugin", "SkyCD.Plugin.FileFormat.Json.Export")]
public sealed class NativeJsonTagRoundTripTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task CatalogMetadata_PreservesTagDefinitionsAndAssignments(bool legacyStringArray, bool ascd)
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
        var tag = new TagDocument { Id = "tag-favorites", Name = "Favorites VALUES (2026)" };
        sourceTags.Save(tag.Id, tag);

        var target = workspace.GetPath(ascd ? "catalog.ascd" : "catalog.json");
        var formatId = ascd ? "legacy-ascd" : "skycd-json";
        var formats = new FileFormatManager([new JsonCatalogPlugin(), new LegacyAscdPlugin()]);
        var save = new CatalogSaveService(formats);
        var tagScope = Assert.Single(CatalogScopeDataService.Collect([], [], sourceTags.GetOrdered(), [], [], []));
        if (ascd)
        {
            Assert.True(await save.SaveAsync(target, sourceCatalog.GetAll(), [tagScope],
                _ => Task.FromResult(false), tagDefinitions: sourceTags.GetOrdered()));
            await using var saved = File.OpenRead(target);
            using var compressed = new System.IO.Compression.DeflateStream(saved, System.IO.Compression.CompressionMode.Decompress);
            using var reader = new StreamReader(compressed);
            Assert.StartsWith("# format: skycd-nf", await reader.ReadLineAsync());
            var comment = await reader.ReadLineAsync();
            Assert.StartsWith("# skycd.metadata ", comment);
            Assert.DoesNotContain("(", comment);
            Assert.StartsWith("{", await reader.ReadLineAsync());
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
            ? (await formats.ReadAsync(new FileFormatReadRequest { FormatId = formatId, Source = stream })).Payload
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
    public async Task SaveToUnsupportedFormat_ReportsTagDefinitionsAsLoss()
    {
        using var workspace = new TestWorkspace();
        var tag = new TagDocument { Id = "tag-favorites", Name = "Favorites" };
        var scope = Assert.Single(CatalogScopeDataService.Collect([], [], [tag], [], [], []));
        CatalogSavePreview? preview = null;
        var service = new CatalogSaveService(new FileFormatManager([new LegacyScdPlugin()]));

        await service.SaveAsync(workspace.GetPath("catalog.scd"), [], [scope], candidate =>
        {
            preview = candidate;
            return Task.FromResult(true);
        }, selectedFormatId: "legacy-scd", tagDefinitions: [tag]);

        Assert.Contains(preview!.Items, item => item.Category == "tags" && item.Name == "tagDefinitions");
    }

    private static IReadOnlyList<CatalogDocument> ExtractEntries(object? payload) =>
        (IReadOnlyList<CatalogDocument>)InvokeImporter("ExtractCatalogEntries", payload);

    private static IReadOnlyList<TagDocument> ExtractTags(object? payload) =>
        (IReadOnlyList<TagDocument>)InvokeImporter("ExtractTagDefinitions", payload);

    private static object InvokeImporter(string methodName, object? payload) =>
        typeof(CatalogImport).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [payload])!;
}

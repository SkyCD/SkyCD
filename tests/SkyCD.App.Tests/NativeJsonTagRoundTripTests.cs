using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App;
using SkyCD.App.PluginHost;
using SkyCD.App.Views;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Split.Models;
using SkyCD.Plugin.Feature.Split.Parsing;
using SkyCD.Presentation.Tags;
using SkyCD.Presentation.Catalog;
using SkyCD.Plugin.FileFormat.Csv;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.FileFormat.Json;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class NativeJsonTagRoundTripTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeJsonSaveAndFreshProfileOpen_PreservesTagDefinitionsAndAssignments(bool legacyStringArray)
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

        var target = workspace.GetPath("catalog.skycd");
        var formats = new FileFormatManager([new JsonCatalogPlugin()]);
        var tagScope = Assert.Single(CatalogScopeDataService.Collect([], [], sourceTags.GetOrdered(), [], [], []));
        var warningShown = false;
        var saved = await new CatalogSaveService(formats).SaveAsync(
            target,
            sourceCatalog.GetAll(),
            [tagScope],
            _ =>
            {
                warningShown = true;
                return Task.FromResult(true);
            },
            selectedFormatId: "skycd-json",
            tagDefinitions: sourceTags.GetOrdered());

        Assert.True(saved);
        Assert.False(warningShown);
        using (var json = JsonDocument.Parse(await File.ReadAllTextAsync(target)))
        {
            var payload = json.RootElement.GetProperty("payload");
            Assert.Equal(1, payload.GetProperty("nodes").GetArrayLength());
            Assert.Equal("tag-favorites", payload.GetProperty("tagDefinitions")[0].GetProperty("id").GetString());
        }

        var loaded = await new CatalogLoadService(formats).LoadAsync(target, (payload, _) =>
            (Entries: ExtractEntries(payload), Tags: ExtractTags(payload)), new Progress<int>(_ => { }));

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeJsonSplitAndFreshProfileOpen_PreservesTagDefinitionsAndAssignments(bool sizeLimited)
    {
        using var workspace = new TestWorkspace();
        using var sourceManager = new DatabaseManager();
        using var sourceDatabase = sourceManager.Connect("default", workspace.GetPath("source-profile"));
        var repositories = new RepositoryManager(sourceManager);
        var catalog = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        var tags = Assert.IsType<TagDocumentRepository>(repositories.For<TagDocument>());
        var assignedTag = new TagDocument { Id = "tag-favorites", Name = "Favorites" };
        var unusedTag = new TagDocument { Id = "tag-unused", Name = new string('x', 2048) };
        tags.Save(assignedTag.Id, assignedTag);
        tags.Save(unusedTag.Id, unusedTag);
        for (var index = 1; index <= 4; index++)
        {
            var id = $"track-{index}";
            catalog.Save(id, new CatalogDocument
            {
                Id = id,
                Name = $"Track {index}",
                Type = CatalogDocumentType.Media,
                Properties = new PropertiesCollection { ["Tags"] = new List<string> { assignedTag.Id } }
            });
        }

        var formats = new FileFormatManager([new JsonCatalogPlugin(), new CsvCatalogPlugin()]);
        var state = new OpenCatalogState();
        state.Attach(catalog);
        var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var host = new CatalogSaveHostApi(repositories, state, () => plugins, () => formats);
        var entries = await new CatalogApiAdapter(state).GetEntriesAsync();
        const string jsonFormat = "skycd-json";
        long byteLimit = 0;
        if (sizeLimited)
        {
            await using var measure = new MemoryStream();
            await host.WriteAsync(jsonFormat, "part #1.skycd", measure, entries.Take(2).ToArray(),
                host.CollectCatalogScopeItems());
            byteLimit = measure.Length;
        }

        var result = await new SplitPlanner(host).SplitAsync(entries, new SplitRequest
        {
            SourceName = "source",
            FormatId = jsonFormat,
            FileNamePattern = "part #N.skycd",
            OutputFolder = workspace.Root,
            MaxEntriesPerPart = sizeLimited ? 4 : 2,
            MaxPartSizeBytes = byteLimit
        }, _ => throw new InvalidOperationException("Native JSON can preserve the tag definitions."));

        Assert.Equal([2, 2], result.Parts.Select(part => part.EntryCount));
        if (sizeLimited)
        {
            Assert.All(result.Parts, part => Assert.Equal(byteLimit, new FileInfo(part.Path).Length));
        }

        foreach (var part in result.Parts)
        {
            var loaded = await new CatalogLoadService(formats).LoadAsync(part.Path, (payload, _) =>
                (Entries: ExtractEntries(payload), Tags: ExtractTags(payload)), new Progress<int>(_ => { }));

            using var freshManager = new DatabaseManager();
            using var freshDatabase =
                freshManager.Connect("default", workspace.GetPath($"fresh-{Path.GetFileNameWithoutExtension(part.Path)}"));
            var freshRepositories = new RepositoryManager(freshManager);
            var freshCatalog = Assert.IsType<CatalogDocumentRepository>(freshRepositories.For<CatalogDocument>());
            var freshTags = Assert.IsType<TagDocumentRepository>(freshRepositories.For<TagDocument>());
            DatabaseGate.InBatch(freshDatabase, () =>
            {
                foreach (var entry in loaded.Entries)
                {
                    freshCatalog.Save(entry.Id, entry);
                }

                CatalogTagDefinitionRestoreService.Replace(freshTags, loaded.Tags);
            });

            var tagService = new CatalogTagService(freshCatalog, freshTags);
            Assert.Equal([(assignedTag.Id, assignedTag.Name), (unusedTag.Id, unusedTag.Name)],
                tagService.GetTags().Select(tag => (tag.Id, tag.Name)));
            Assert.All(loaded.Entries, entry => Assert.Equal([assignedTag.Id], tagService.GetEntryTagIds(entry.Id)));
        }

        var scope = host.CollectCatalogScopeItems();
        var csvLoss = host.AssessDataLoss("skycd-csv", "part #1.csv", entries, scope);
        Assert.Contains(csvLoss, item => item.Category == CatalogScopeDataService.TagDefinitionsCategory &&
            item.Name == CatalogScopeDataService.TagDefinitionsName && item.AffectedCount == 2);
    }

    private static IReadOnlyList<CatalogDocument> ExtractEntries(object? payload) =>
        (IReadOnlyList<CatalogDocument>)InvokeImporter("ExtractCatalogEntries", payload);

    private static IReadOnlyList<TagDocument> ExtractTags(object? payload) =>
        (IReadOnlyList<TagDocument>)InvokeImporter("ExtractTagDefinitions", payload);

    private static object InvokeImporter(string methodName, object? payload) =>
        typeof(MainWindow).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [payload])!;
}

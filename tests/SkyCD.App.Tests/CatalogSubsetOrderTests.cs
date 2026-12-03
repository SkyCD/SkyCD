using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App.PluginHost;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Split.Models;
using SkyCD.Plugin.Feature.Split.Parsing;
using SkyCD.Plugin.FileFormat.Toml;
using SkyCD.Plugin.FileFormat.Xml;
using SkyCD.Plugin.FileFormat.Yaml;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CatalogSubsetOrderTests
{
    [Theory]
    [InlineData("skycd-xml", ".xml", "2", "10")]
    [InlineData("skycd-toml", ".toml", "10", "2")]
    [InlineData("skycd-yaml", ".yaml", "10", "2")]
    public async Task SplitPreservesSliceOrderAndSaveAsKeepsCanonicalOrder(
        string formatId, string extension, string firstCanonicalId, string secondCanonicalId)
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        using var database = databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var repository = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        CatalogDocument[] documents =
        [
            new() { Id = "30", Name = "Folder", Type = CatalogDocumentType.Folder },
            new() { Id = "2", ParentId = "30", Name = "Zulu" },
            new() { Id = "10", ParentId = "30", Name = "Alpha" }
        ];
        foreach (var document in documents)
        {
            repository.Save(document.Id, document);
        }

        var state = new OpenCatalogState();
        state.Attach(repository);
        var entries = (await new CatalogApiAdapter(state).GetEntriesAsync()).ToDictionary(entry => entry.Id);
        var slice = documents.Select(document => entries[document.Id]).ToArray();
        var formats = new FileFormatManager([new XmlCatalogPlugin(), new TomlCatalogPlugin(), new YamlCatalogPlugin()]);
        var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var saveHost = new CatalogSaveHostApi(repositories, state, () => plugins, () => formats);
        var partName = "part-1" + extension;

        await using var target = new MemoryStream();
        await saveHost.WriteAsync(formatId, partName, target, slice, []);
        target.Position = 0;
        var measured = await ReadAsync(formats, formatId, partName, target);
        Assert.Equal([("30", ""), ("2", "30"), ("10", "30")], measured);

        var partPath = workspace.GetPath(partName);
        await saveHost.WriteFileAsync(formatId, partPath, slice, []);
        await using var partStream = File.OpenRead(partPath);
        Assert.Equal(measured, await ReadAsync(formats, formatId, partName, partStream));

        var split = await new SplitPlanner(saveHost).SplitAsync(slice, new SplitRequest
        {
            SourceName = "catalog",
            OutputFolder = workspace.GetPath("split"),
            FileNamePattern = "part-#N" + extension,
            FormatId = formatId,
            MaxEntriesPerPart = documents.Length,
            MaxPartSizeBytes = 1024 * 1024
        }, _ => Task.FromResult(true));
        var splitPart = Assert.Single(split.Parts);
        await using var splitStream = File.OpenRead(splitPart.Path);
        Assert.Equal(measured, await ReadAsync(formats, formatId, Path.GetFileName(splitPart.Path), splitStream));

        var catalogName = "catalog" + extension;
        var catalogPath = workspace.GetPath(catalogName);
        Assert.True(await new CatalogSaveService(formats).SaveAsync(catalogPath, documents, [],
            confirmLoss: null, selectedFormatId: formatId));
        await using var catalogStream = File.OpenRead(catalogPath);
        Assert.Equal([(firstCanonicalId, "30"), (secondCanonicalId, "30"), ("30", "")],
            await ReadAsync(formats, formatId, catalogName, catalogStream));
    }

    private static async Task<(string Id, string ParentId)[]> ReadAsync(FileFormatManager manager,
        string formatId, string filename, Stream source)
    {
        var reopened = await manager.ReadAsync(new FileFormatReadRequest
        {
            FormatId = formatId,
            FileName = filename,
            Source = source
        });
        var rows = Assert.IsType<List<Dictionary<string, object?>>>(reopened.Payload);
        return rows.Select(row => ((string)row["nodeId"]!, row["parentId"]?.ToString() ?? string.Empty)).ToArray();
    }
}

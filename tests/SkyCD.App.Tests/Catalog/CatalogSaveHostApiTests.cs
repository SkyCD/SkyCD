using SkyCD.Core.Catalog;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App.PluginHost;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Sample.CatalogFixture;
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.FileFormat.LegacySkyCD;
#endif
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CatalogSaveHostApiTests
{
#if MARKETPLACE_CONFORMANCE
    [Fact]
    public async Task LegacyPartExportPreservesRealLibraryRootAndChildren()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        using var database = databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var repository = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        repository.Save("library", new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder });
        repository.Save("file", new CatalogDocument { Id = "file", Name = "note.txt", ParentId = "library", Size = 24 });
        var state = new OpenCatalogState();
        state.Attach(repository);
        var catalog = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception).ForPlugin("export-test");
        var records = await catalog.ReadDocumentsAsync().ToArrayAsync();
        var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var formats = new FileFormatManager([new LegacyScdPlugin()]);
        var writer = new CatalogSaveHostApi(repositories, state, () => plugins, () => formats)
            .FileFormats.GetWriter("legacy-scd");
        var output = workspace.GetPath("part.scd");

        await writer.WriteAsync(output, records.ToAsyncEnumerable());

        var parsed = await new LegacyScdPlugin().ReadAsync(output).Records.ToArrayAsync();
        Assert.Contains(parsed, entry => entry.Path == @"Library\");
        Assert.Contains(parsed, entry => entry.Path == @"Library\note.txt");

        var rootOnly = workspace.GetPath("root-only.scd");
        await writer.WriteAsync(rootOnly, records.Where(record => record.Id == "library").ToAsyncEnumerable());
        var rootRecord = Assert.Single(await new LegacyScdPlugin().ReadAsync(rootOnly).Records.ToArrayAsync());
        Assert.Equal(@"Library\", rootRecord.Path);
    }

    [Fact]
    public void FormatsAreAvailableWithoutAnOpenCatalog()
    {
        var formats = new FileFormatManager([new LegacyScdPlugin(),
            new SkyCD.Plugin.FileFormat.Csv.Export.CsvCatalogPlugin()]);
        using var database = new DatabaseManager();
        var service = new CatalogSaveHostApi(new RepositoryManager(database), new OpenCatalogState(),
            () => throw new InvalidOperationException(), () => formats).FileFormats;
        var export = Assert.Single(service.ExportOnlyFormats);

        Assert.Contains(service.ReadableFormats, format => format.FormatId == "legacy-scd");
        Assert.DoesNotContain(service.ReadableFormats, format => format.FormatId == export.FormatId);
        Assert.Contains(service.WritableFormats, format => format.FormatId == "legacy-scd");
        Assert.Contains(service.WritableFormats, format => format.FormatId == export.FormatId);
        Assert.Equal(export.FormatId, service.DefaultExportFormatId);
        Assert.Equal("legacy-scd", service.GetReader("catalog.scd").SupportedFormat.FormatId);
    }
#endif

    [Fact]
    public async Task ExportSnapshotKeepsOriginalRecordsAfterTheCatalogCloses()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        using var database = databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var repository = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        repository.Save("item", new CatalogDocument
        {
            Id = "item",
            Name = "Original",
            Status = "original",
            Properties =
            {
                ["Title"] = "Example",
                [InternetSourceRefreshSettings.ProtectedCredentialReferenceKey] = "private-reference"
            }
        });
        var state = new OpenCatalogState { Path = workspace.GetPath("original.json") };
        state.Attach(repository);
        var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var formats = new FileFormatManager([new JsonWriterFixture(), new AscdCatalogFixture()]);
        var saveHost = new CatalogSaveHostApi(repositories, state, () => plugins, () => formats).FileFormats;
        var reader = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception).ForPlugin("snapshot-test");
        var read = reader.ReadDocumentsAsync();
        var records = await reader.ReadDocumentsAsync().ToArrayAsync();
        Assert.Equal("legacy-ascd", saveHost.DefaultWritingFormatId);
        const string partName = "part.json";
        var writer = saveHost.GetWriter("skycd-json");
        Assert.Equal("skycd-json", writer.SupportedFormat.FormatId);
        var before = workspace.GetPath("before.json");
        await WriteAsync(writer, partName, records.ToAsyncEnumerable(), before);

        repository.Save("item", new CatalogDocument { Id = "item", Name = "Changed" });
        formats = new FileFormatManager([]);
        Assert.Empty(saveHost.WritableFormats);
        Assert.Null(saveHost.DefaultWritingFormatId);
        Assert.Null(saveHost.DefaultExportFormatId);
        state.Attach(null);

        var record = Assert.Single(records);
        var readRecord = Assert.Single(await read.ToArrayAsync());
        await Assert.ThrowsAsync<CatalogSaveSourceChangedException>(async () =>
            await WriteAsync(writer, partName, Generate(readRecord), workspace.GetPath("closed.json")));
        Assert.Empty(await reader.ReadDocumentsAsync().ToArrayAsync());
        Assert.Equal(record.Id, readRecord.Id);
        Assert.Equal(record.Name, readRecord.Name);
        Assert.Equal(record.Path, readRecord.Path);
        Assert.Equal(record.Properties, readRecord.Properties);
        Assert.Equal("Original", record.Name);
        Assert.Equal("Example", record.Properties["Title"]);
        Assert.False(record.Properties.ContainsKey(InternetSourceRefreshSettings.ProtectedCredentialReferenceKey));
        var after = workspace.GetPath("after.json");
        var length = await WriteAsync(writer, partName, records.ToAsyncEnumerable(), after);
        Assert.Equal(await File.ReadAllBytesAsync(before), await File.ReadAllBytesAsync(after));
        Assert.Equal(new FileInfo(after).Length, length);

        var rejected = workspace.GetPath("rejected.json");
        await Assert.ThrowsAsync<CatalogSaveSourceChangedException>(() =>
            WriteAsync(writer, partName, Generate(record with { Name = "Uncaptured" }), rejected));
        Assert.False(File.Exists(rejected));
        await Assert.ThrowsAsync<IOException>(() =>
            WriteAsync(writer, partName, Generate(record), after));
        Assert.Equal(length, new FileInfo(after).Length);
    }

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
        var catalog = new CatalogServiceHost(openCatalog, () => throw new InvalidOperationException(),
            (_, exception) => throw exception).ForPlugin("split-test");
        var records = await catalog.ReadDocumentsAsync().OrderByDescending(entry => entry.Id).ToArrayAsync();
        var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var formats = new FileFormatManager([new JsonWriterFixture(), new AscdCatalogFixture()]);
        var saveHost = new CatalogSaveHostApi(repositories, openCatalog, () => plugins, () => formats).FileFormats;
        const string formatId = "skycd-json";
        const string filename = "part.json";
        var writer = saveHost.GetWriter(formatId);

        var target = workspace.GetPath("measured.json");
        await WriteAsync(writer, filename, records.ToAsyncEnumerable(), target);
        await using var measuredFile = File.OpenRead(target);
        using var measured = await JsonDocument.ParseAsync(measuredFile);
        var rows = measured.RootElement.GetProperty("payload");
        Assert.Equal(["second", "first"], rows.EnumerateArray().Select(row => row.GetProperty("id").GetString()));
        Assert.Equal("original", rows[1].GetProperty("status").GetString());

        repository.Save("first", new CatalogDocument { Id = "first", Name = "First", Status = "updated" });

        var updated = await catalog.ReadDocumentsAsync().OrderByDescending(entry => entry.Id).ToArrayAsync();
        var first = Assert.Single(updated, entry => entry.Id == "first");
        var path = workspace.GetPath(filename);
        await WriteAsync(writer, filename, Generate(first), path);
        await using var file = File.OpenRead(path);
        using var written = await JsonDocument.ParseAsync(file);
        var writtenRow = Assert.Single(written.RootElement.GetProperty("payload").EnumerateArray());
        Assert.Equal("first", writtenRow.GetProperty("id").GetString());
        Assert.Equal("updated", writtenRow.GetProperty("status").GetString());

        await Assert.ThrowsAsync<CatalogSaveSourceChangedException>(async () =>
            await WriteAsync(writer, filename, Generate(first with { Id = "missing" }), workspace.GetPath("missing.json")));

        await Task.WhenAll(Enumerable.Range(0, 8).Select(async index =>
        {
            var concurrentPath = workspace.GetPath($"concurrent-{index}.json");
            await WriteAsync(writer, filename, updated.ToAsyncEnumerable(), concurrentPath);
            await using var concurrentTarget = File.OpenRead(concurrentPath);
            using var concurrent = await JsonDocument.ParseAsync(concurrentTarget);
            var concurrentRows = concurrent.RootElement.GetProperty("payload");
            Assert.Equal(["second", "first"],
                concurrentRows.EnumerateArray().Select(row => row.GetProperty("id").GetString()));
            Assert.Equal("updated", concurrentRows[1].GetProperty("status").GetString());
        }));

        await Assert.ThrowsAsync<CatalogSaveSourceChangedException>(async () =>
            await WriteAsync(writer, filename, new[] { records[0], first }.ToAsyncEnumerable(), workspace.GetPath("mixed.json")));
    }

    [Fact]
    public async Task SelectionAssessmentPassesOriginalParentToWriter()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        using var database = databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var repository = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        repository.Save("parent", new CatalogDocument { Id = "parent", Name = "Folder", Type = CatalogDocumentType.Folder });
        repository.Save("child", new CatalogDocument { Id = "child", Name = "note.txt", ParentId = "parent" });
        var state = new OpenCatalogState();
        state.Attach(repository);
        var catalog = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception).ForPlugin("export-test");
        var selected = catalog.ReadDocumentsAsync().Where(record => record.Id == "child");
        var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var formats = new FileFormatManager([new ParentAssessmentWriter()]);
        var writer = new CatalogSaveHostApi(repositories, state, () => plugins, () => formats)
            .FileFormats.GetWriter("parent-assessment");

        var losses = await writer.AssessDataLossAsync("selection.txt", selected);

        Assert.Contains(losses, loss => loss.Name == FileFormatDataLossFields.ParentId && loss.Sample == "parent");
    }

    private sealed class ParentAssessmentWriter : IFileWriter
    {
        public FileFormatDescriptor SupportedFormat => new("parent-assessment", "Parent assessment", [".txt"], [], false, true);

        public async Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
            IAsyncEnumerable<CatalogRecord> records, System.Threading.CancellationToken cancellationToken)
        {
            var record = Assert.Single(await records.ToArrayAsync(cancellationToken));
            Assert.Null(record.Path);
            return [new(FileFormatDataLossCategories.Entries, FileFormatDataLossFields.ParentId, 1, record.ParentId)];
        }

        public Task<long> WriteAsync(string destinationPath, IAsyncEnumerable<CatalogRecord> records,
            IReadOnlyDictionary<string, object?>? metadata, System.Threading.CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private static Task<long> WriteAsync(IFileWriter writer, string fileName,
        IAsyncEnumerable<CatalogRecord> records, string path) =>
        writer.WriteAsync(path, records);

    private static async IAsyncEnumerable<CatalogRecord> Generate(CatalogRecord record)
    {
        await Task.Yield();
        yield return record;
    }
}

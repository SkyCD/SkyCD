using SkyCD.Plugin.Runtime.Hosting;
using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Scope;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using static SkyCD.App.Tests.DataLossFixture;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.Database.Catalog.Queries;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.App.Exceptions;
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

using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.SDK.FileFormats.Writing;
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
        using var catalogHost = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: databaseManager);
        var service = catalogHost.ForPlugin("export-test");
        using var catalog = service.Active;
        var records = await catalog.Items.GetAll().ToArrayAsync();
        var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options), new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var formats = new FileFormatManager([new LegacyScdPlugin()]);
        var writer = new CatalogSaveHostApi(repositories, state, () => plugins, () => formats)
            .FileFormats.GetWriter("legacy-scd");
        var output = workspace.GetPath("part.scd");

        await writer.WriteAsync(output, catalog);

        using var parsedCatalog = new CatalogItemCollection([]);
        await new LegacyScdPlugin().ReadAsync(output, parsedCatalog);
        var parsed = await parsedCatalog.Items.GetAll().ToArrayAsync();
        Assert.Contains(parsed, entry => entry.Path == @"Library\");
        Assert.Contains(parsed, entry => entry.Path == @"Library\note.txt");

        var rootOnly = workspace.GetPath("root-only.scd");
        using var part = service.CreateTemporary();
        await part.Items.ReplaceAsync(records.Where(record => record.Id == "library").ToAsyncEnumerable());
        await writer.WriteAsync(rootOnly, part);
        using var rootCatalog = new CatalogItemCollection([]);
        await new LegacyScdPlugin().ReadAsync(rootOnly, rootCatalog);
        var rootRecord = Assert.Single(await rootCatalog.Items.GetAll().ToArrayAsync());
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
    public async Task TemporaryCatalogKeepsOriginalSnapshotAfterApplicationCatalogCloses()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var repository = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        repository.Save("item", new CatalogDocument
        {
            Id = "item",
            Name = "Original",
            Status = "original",
            Properties = { ["Title"] = "Example", [InternetSourceRefreshSettings.ProtectedCredentialReferenceKey] = "private-reference" }
        });
        var state = new OpenCatalogState { Path = workspace.GetPath("original.json") };
        state.Attach(repository);
        using var catalogHost = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: databaseManager);
        var catalogService = catalogHost.ForPlugin("snapshot-test");
        using var active = catalogService.Active;
        using var part = catalogService.CreateTemporary();
        await part.Items.ReplaceAsync(active.Items.GetAll());
        var record = Assert.Single(await part.Items.GetAll().ToArrayAsync());
        Assert.Equal("Original", record.Name);
        Assert.False(record.Properties.ContainsKey(InternetSourceRefreshSettings.ProtectedCredentialReferenceKey));
        var formats = new FileFormatManager([new JsonWriterFixture(), new AscdCatalogFixture()]);
        var saveHost = CreateFileFormats(repositories, state, () => formats);
        var writer = saveHost.GetWriter("skycd-json");
        var before = workspace.GetPath("before.json");
        await writer.WriteAsync(before, part);

        repository.Save("item", new CatalogDocument { Id = "item", Name = "Changed" });
        state.Attach(null);
        var after = workspace.GetPath("after.json");
        await writer.WriteAsync(after, part);
        Assert.Equal(await File.ReadAllBytesAsync(before), await File.ReadAllBytesAsync(after));
        var rejected = workspace.GetPath("rejected.json");
        await Assert.ThrowsAsync<CatalogSaveSourceChangedException>(() => writer.WriteAsync(rejected, active));
        Assert.False(File.Exists(rejected));
        await Assert.ThrowsAsync<IOException>(() => writer.WriteAsync(after, part));
    }

    [Fact]
    public async Task TemporaryCatalogKeepsPartOrderAndCurrentMetadata()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var repository = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        repository.Save("first", new CatalogDocument { Id = "first", Name = "First", Status = "original" });
        repository.Save("second", new CatalogDocument { Id = "second", Name = "Second", Status = "unchanged" });
        var state = new OpenCatalogState(); state.Attach(repository);
        using var catalogHost = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: databaseManager);
        var catalogService = catalogHost.ForPlugin("split-test");
        using var active = catalogService.Active;
        using var part = catalogService.CreateTemporary();
        await part.Items.ReplaceAsync(active.Items.GetAll().OrderByDescending(entry => entry.Id));
        var formats = new FileFormatManager([new JsonWriterFixture()]);
        var writer = CreateFileFormats(repositories, state, () => formats).GetWriter("skycd-json");
        var target = workspace.GetPath("measured.json");
        await writer.WriteAsync(target, part);
        using var measured = JsonDocument.Parse(await File.ReadAllTextAsync(target));
        var rows = measured.RootElement.GetProperty("payload");
        Assert.Equal(["second", "first"], rows.EnumerateArray().Select(row => row.GetProperty("id").GetString()));
        Assert.Equal("original", rows[1].GetProperty("status").GetString());
        repository.Save("first", new CatalogDocument { Id = "first", Name = "First", Status = "updated" });
        using var updated = catalogService.CreateTemporary();
        await updated.Items.ReplaceAsync(active.Items.GetAll().Where(entry => entry.Id == "first"));
        var path = workspace.GetPath("updated.json");
        await writer.WriteAsync(path, updated);
        using var written = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        var writtenRow = Assert.Single(written.RootElement.GetProperty("payload").EnumerateArray());
        Assert.Equal("updated", writtenRow.GetProperty("status").GetString());
    }

    [Fact]
    public async Task LossAssessmentReceivesOriginalParentLinkForStandalonePart()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var repository = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        repository.Save("parent", new CatalogDocument { Id = "parent", Name = "Parent", Type = CatalogDocumentType.Folder });
        repository.Save("child", new CatalogDocument { Id = "child", Name = "Child", ParentId = "parent" });
        var state = new OpenCatalogState(); state.Attach(repository);
        using var catalogHost = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: databaseManager);
        var catalogService = catalogHost.ForPlugin("export-test");
        using var active = catalogService.Active;
        using var part = catalogService.CreateTemporary();
        await part.Items.ReplaceAsync(active.Items.GetAll().Where(entry => entry.Id == "child"));
        var formats = new FileFormatManager([new ParentAssessmentWriter()]);
        var writer = CreateFileFormats(repositories, state, () => formats).GetWriter("parent-assessment");
        var losses = await writer.AssessDataLossAsync("selection.txt", part);
        Assert.Equal(1, losses[FileFormatDataLossCategories.EntryParentIds]);
        await writer.WriteAsync(workspace.GetPath("selection.txt"), part);
    }

    [Fact]
    public async Task WritersCanQueryScalarsAndRejectChangedCatalogAfterAssessment()
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var repository = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        repository.Save("one", new CatalogDocument { Id = "one", Name = "One", Size = 24 });
        repository.Save("two", new CatalogDocument { Id = "two", Name = "Two", Size = 48 });
        var state = new OpenCatalogState(); state.Attach(repository);
        using var catalogHost = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: databaseManager);
        using var catalog = catalogHost.ForPlugin("query-test").Active;
        var formats = new FileFormatManager([new QueryWriter()]);
        var writer = CreateFileFormats(repositories, state, () => formats).GetWriter("query-test");
        Assert.Equal(1, (await writer.AssessDataLossAsync("selection.txt", catalog))[FileFormatDataLossCategories.EntrySizes]);
        repository.Save("two", new CatalogDocument { Id = "two", Name = "Changed", Size = 48 });
        var rejected = workspace.GetPath("rejected.txt");
        await Assert.ThrowsAsync<CatalogSaveSourceChangedException>(() => writer.WriteAsync(rejected, catalog));
        Assert.False(File.Exists(rejected));
        await writer.AssessDataLossAsync("selection.txt", catalog);
        var output = workspace.GetPath("accepted.txt");
        await writer.WriteAsync(output, catalog);
        Assert.Equal("Changed", await File.ReadAllTextAsync(output));
    }

    private static IFileFormatService CreateFileFormats(RepositoryManager repositories, OpenCatalogState state, Func<FileFormatManager> formats)
    {
        var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options), new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        return new CatalogSaveHostApi(repositories, state, () => plugins, formats).FileFormats;
    }

    private sealed class ParentAssessmentWriter : IFileWriterCapability
    {
        public FileFormatDescriptor SupportedFormat => new("parent-assessment", "Parent assessment", [".txt"], [], false, true);

        public async Task<FileFormatDataLossCollection> AssessDataLossAsync(string fileName,
            ICatalog catalog,
            System.Threading.CancellationToken cancellationToken = default)
        {
            var record = Assert.Single(await catalog.Items.GetAll(cancellationToken).ToArrayAsync(cancellationToken));
            Assert.Null(record.Path);
            var query = catalog.Items;
            Assert.Equal(1, query.Count(entry => entry.ParentId == "parent"));
            Assert.Equal("parent", Assert.Single(await query.Select(entry => entry.ParentId).ToListAsync(cancellationToken)));
            return Loss(FileFormatDataLossCategories.EntryParentIds, 1);
        }

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog,
            System.Threading.CancellationToken cancellationToken)
        {
            var query = catalog.Items;
            Assert.Equal(1, query.Count(entry => entry.ParentId == null));
            Assert.Null(Assert.Single(await query.Select(entry => entry.ParentId).ToListAsync(cancellationToken)));
            await File.WriteAllTextAsync(destinationPath, "written", cancellationToken);
            return new FileInfo(destinationPath).Length;
        }
    }

    private sealed class QueryWriter : IFileWriterCapability
    {
        public FileFormatDescriptor SupportedFormat => new("query-test", "Query", [".txt"], [], false, true);

        public Task<FileFormatDataLossCollection> AssessDataLossAsync(string fileName,
            ICatalog catalog,
            System.Threading.CancellationToken cancellationToken = default) =>
            Task.FromResult(Loss(FileFormatDataLossCategories.EntrySizes, catalog.Items.LongCount(record => record.Size > 24)));

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog,
            System.Threading.CancellationToken cancellationToken)
        {
            var names = await catalog.Items.Where(record => record.Size > 24).Select(record => record.Name)
                .ToListAsync(cancellationToken);
            await File.WriteAllTextAsync(destinationPath, string.Join("\n", names), cancellationToken);
            return new FileInfo(destinationPath).Length;
        }
    }
}

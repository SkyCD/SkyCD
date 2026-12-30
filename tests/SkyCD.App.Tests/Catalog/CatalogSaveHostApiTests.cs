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
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App.PluginHost;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Sample.CatalogFixture;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;

using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CatalogSaveHostApiTests
{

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
        var length = await writer.WriteAsync(after, part);
        Assert.Equal(new FileInfo(after).Length, length);
        Assert.Equal(await File.ReadAllBytesAsync(before), await File.ReadAllBytesAsync(after));
        var rejected = workspace.GetPath("rejected.json");
        await Assert.ThrowsAsync<CatalogSaveSourceChangedException>(() => writer.WriteAsync(rejected, active));
        Assert.False(File.Exists(rejected));
        await File.WriteAllTextAsync(after, "existing destination");
        await Assert.ThrowsAsync<IOException>(() => writer.WriteAsync(after, part));
        Assert.Equal("existing destination", await File.ReadAllTextAsync(after));
        Assert.Empty(Directory.GetDirectories(workspace.Root, ".skycd-save-*"));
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CatalogSwitchDuringPlanningKeepsPluginWriteBoundToItsSource(bool temporary)
    {
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);
        // Give the host fallback its own statuses so the test can identify the working catalog's scope.
        var repositories = new RepositoryManager(databaseManager, null,
            (type, name) => type == typeof(StatusVariantDocument) ? "host_" + name : name);
        var repository = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        var statuses = (StatusVariantDocumentRepository)repositories.For<StatusVariantDocument>();
        statuses.Save("active-status", new StatusVariantDocument { Id = "active-status", Name = "Active status" });
        var state = new OpenCatalogState { Path = workspace.GetPath("original.scd") };
        state.Attach(repository);
        state.FileFormatId = "original-format";
        using var catalogHost = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: databaseManager);
        var catalogService = catalogHost.ForPlugin("planning-test");
        using var catalog = temporary ? catalogService.CreateTemporary() : catalogService.Active;
        if (temporary)
        {
            var partRepositories = ((IWorkingCatalogRepository)catalog).Repositories!;
            var partStatuses = (StatusVariantDocumentRepository)partRepositories.For<StatusVariantDocument>();
            partStatuses.Save("part-first", new StatusVariantDocument { Id = "part-first", Name = "Part first" });
            partStatuses.Save("part-second", new StatusVariantDocument { Id = "part-second", Name = "Part second" });
        }

        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var metadata = temporary ? default : ("original.scd", "original-format");
        var formats = new FileFormatManager([new PlanningWriter("planned", "original writer", resume.Task, metadata)]);
        var fileFormats = CreateFileFormats(repositories, state, () => formats);
        var writer = fileFormats.GetWriter("planned");
        var assessment = writer.AssessDataLossAsync("planned.txt", catalog);
        Assert.False(assessment.IsCompleted);

        state.AdvanceGeneration();
        state.Path = workspace.GetPath("replacement.scd");
        state.FileFormatId = "replacement-format";
        formats = new FileFormatManager([
            new PlanningWriter("planned", "replacement writer", Task.CompletedTask),
            new PlanningWriter("other", "other writer", Task.CompletedTask)
        ]);
        resume.SetResult();

        var loss = await assessment;
        Assert.Equal(temporary ? 2 : 1, loss[FileFormatDataLossCategories.Statuses]);
        var destination = workspace.GetPath("planned.txt");
        if (temporary)
        {
            var other = fileFormats.GetWriter("other");
            await other.AssessDataLossAsync("other.txt", catalog);
            await writer.WriteAsync(destination, catalog);
            Assert.Equal("original writer", await File.ReadAllTextAsync(destination));

            var otherDestination = workspace.GetPath("other.txt");
            await other.WriteAsync(otherDestination, catalog);
            Assert.Equal("other writer", await File.ReadAllTextAsync(otherDestination));
        }
        else
        {
            await Assert.ThrowsAsync<CatalogSaveSourceChangedException>(() => writer.WriteAsync(destination, catalog));
            Assert.False(File.Exists(destination));
        }
    }

    private sealed class PlanningWriter(string formatId, string contents, Task resume,
        (string? FileName, string? FormatId) metadata = default) : IFileWriterCapability
    {
        public FileFormatDescriptor SupportedFormat { get; } = new(formatId, formatId, [".txt"], [], false, true);

        public async Task<FileFormatDataLossCollection> AssessDataLossAsync(string fileName, ICatalog catalog,
            CancellationToken cancellationToken = default)
        {
            await resume.WaitAsync(cancellationToken);
            Assert.Equal(metadata.FileName, catalog.FileName);
            Assert.Equal(metadata.FormatId, catalog.FileFormatId);

            return new FileFormatDataLossCollection();
        }

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken)
        {
            await File.WriteAllTextAsync(destinationPath, contents, cancellationToken);
            return new FileInfo(destinationPath).Length;
        }
    }

    private static IFileFormatService CreateFileFormats(RepositoryManager repositories, OpenCatalogState state, Func<FileFormatManager> formats)
    {
        var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(PluginRuntimeProfile.Default), new DiscoveredPluginFactory(),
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

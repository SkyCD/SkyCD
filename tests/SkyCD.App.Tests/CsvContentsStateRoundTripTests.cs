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
using SkyCD.Plugin.FileFormat.Csv;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CsvContentsStateRoundTripTests
{
    private const string CsvFormatId = "skycd-csv";

    [Fact]
    public async Task SaveAs_CanDeclineScanStateLossBeforeReplacingDestination()
    {
        using var workspace = new TestWorkspace();
        var documents = CreateMedia();
        var destination = workspace.CreateFile("catalog.csv", "existing destination");
        var formats = new FileFormatManager([new CsvCatalogPlugin()]);
        var saver = new CatalogSaveService(formats);
        var confirmations = 0;

        Assert.False(await saver.SaveAsync(destination, documents, [], preview =>
        {
            confirmations++;
            AssertContentsStateWarning(preview.Items);
            return Task.FromResult(false);
        }, selectedFormatId: CsvFormatId));
        Assert.Equal(1, confirmations);
        Assert.Equal("existing destination", await File.ReadAllTextAsync(destination));

        Assert.True(await saver.SaveAsync(destination, documents, [], preview =>
        {
            AssertContentsStateWarning(preview.Items);
            return Task.FromResult(true);
        }, selectedFormatId: CsvFormatId));

        var reopened = await ReopenAsync(formats, destination);
        AssertContentsStatesAfterReopen(documents, reopened);
    }

    [Fact]
    public async Task Split_CanDeclineScanStateLossBeforeCreatingOutputAndReopensEachAcceptedPart()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        using var sourceDatabase = database.Connect("default", workspace.GetPath("source-profile"));
        var repositories = new RepositoryManager(database);
        var catalog = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        var documents = CreateMedia();
        foreach (var document in documents)
        {
            catalog.Save(document.Id, document);
        }

        var formats = new FileFormatManager([new CsvCatalogPlugin()]);
        var state = new OpenCatalogState();
        state.Attach(catalog);
        var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var host = new CatalogSaveHostApi(repositories, state, () => plugins, () => formats);
        var entries = await new CatalogApiAdapter(state).GetEntriesAsync();
        var output = workspace.GetPath("parts");
        var request = new SplitRequest
        {
            SourceName = "catalog",
            FormatId = CsvFormatId,
            FileNamePattern = "part #N.csv",
            OutputFolder = output,
            MaxEntriesPerPart = 1
        };
        var planner = new SplitPlanner(host);
        var declinedConfirmations = 0;
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            planner.SplitAsync(entries, request, preview =>
            {
                declinedConfirmations++;
                AssertContentsStateWarning(preview.FormatLosses);
                return Task.FromResult(false);
            }));
        Assert.Equal(1, declinedConfirmations);
        Assert.False(Directory.Exists(output));

        var acceptedConfirmations = 0;
        var result = await planner.SplitAsync(entries, request, preview =>
        {
            acceptedConfirmations++;
            AssertContentsStateWarning(preview.FormatLosses);
            return Task.FromResult(true);
        });
        Assert.Equal(1, acceptedConfirmations);
        Assert.Equal(3, result.Parts.Count);

        var reopened = new List<CatalogDocument>();
        foreach (var part in result.Parts)
        {
            reopened.Add(Assert.Single(await ReopenAsync(formats, part.Path)));
        }

        AssertContentsStatesAfterReopen(documents, reopened);
        Assert.Equal(documents.OrderBy(document => document.Id).Select(document => (document.Id, document.ContentsState)),
            catalog.GetAll().OrderBy(document => document.Id).Select(document => (document.Id, document.ContentsState)));
    }

    private static CatalogDocument[] CreateMedia() =>
    [
        new() { Id = "complete", Name = "Complete disc", Type = CatalogDocumentType.Media },
        new()
        {
            Id = "unscanned", Name = "Unscanned disc", Type = CatalogDocumentType.Media,
            ContentsState = CatalogContentsState.NotScanned
        },
        new()
        {
            Id = "partial", Name = "Partial disc", Type = CatalogDocumentType.Media,
            ContentsState = CatalogContentsState.Incomplete
        }
    ];

    private static void AssertContentsStateWarning(IReadOnlyList<FileFormatDataLossItem> items)
    {
        var warning = Assert.Single(items, item => item.Category == FileFormatDataLossCategories.Entries &&
            item.Name == FileFormatDataLossFields.ContentsState);
        Assert.Equal(2, warning.AffectedCount);
        Assert.Contains("Unscanned disc", warning.Sample);
        Assert.Contains("Partial disc", warning.Sample);
        Assert.DoesNotContain("Complete disc", warning.Sample);
    }

    private static Task<IReadOnlyList<CatalogDocument>> ReopenAsync(FileFormatManager formats, string path) =>
        new CatalogLoadService(formats).LoadAsync(path, (payload, _) => CatalogImportTests.Extract(payload!),
            new Progress<int>(_ => { }));

    private static void AssertContentsStatesAfterReopen(
        IReadOnlyList<CatalogDocument> source, IReadOnlyList<CatalogDocument> reopened)
    {
        Assert.Equal(source.OrderBy(document => document.Id).Select(document => (document.Id, document.Name, document.Type)),
            reopened.OrderBy(document => document.Id).Select(document => (document.Id, document.Name, document.Type)));
        Assert.All(reopened, document => Assert.Equal(CatalogContentsState.Known, document.ContentsState));
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App.PluginHost;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Split.Models;
using SkyCD.Plugin.Feature.Split.Parsing;
using SkyCD.Plugin.FileFormat.Csv;
using SkyCD.Plugin.FileFormat.Json;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CatalogPropertyCollisionLossTests
{
    [Theory]
    [InlineData("tr-TR")]
    [InlineData("en-US")]
    public async Task SaveAs_CollisionWarningCanBeDeclinedAndAcceptedSaveKeepsTheOriginalPair(string saveCulture)
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("catalog.json", "previous file");
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            var document = MakeDocument("one");
            var original = document.Properties.ToArray();
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(saveCulture);
            var formats = new FileFormatManager([new JsonCatalogPlugin()]);
            var saver = new CatalogSaveService(formats);

            Assert.False(await saver.SaveAsync(path, [document], [], preview =>
            {
                AssertCollisionWarning(preview.Items, "one", 1);
                return Task.FromResult(false);
            }, selectedFormatId: "skycd-json"));
            Assert.Equal("previous file", await File.ReadAllTextAsync(path));

            Assert.False(await saver.SaveAsync(path, [document], [], confirmLoss: null, selectedFormatId: "skycd-json"));
            Assert.Equal("previous file", await File.ReadAllTextAsync(path));

            Assert.True(await saver.SaveAsync(path, [document], [], preview =>
            {
                AssertCollisionWarning(preview.Items, "one", 1);
                return Task.FromResult(true);
            }, selectedFormatId: "skycd-json"));

            await AssertKeptOriginalPairAsync(path, original[0]);
            Assert.Equal(original, document.Properties);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public async Task Split_WarnsOnceAcrossAllPartsAndDoesNotMutateTheSource()
    {
        using var workspace = new TestWorkspace();
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            using var database = new DatabaseManager();
            using var connection = database.Connect("default", workspace.GetPath("catalog"));
            var repositories = new RepositoryManager(database);
            var source = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
            foreach (var id in new[] { "one", "two" })
            {
                source.Save(id, MakeDocument(id));
            }

            var original = source.GetAll().ToDictionary(document => document.Id,
                document => document.Properties.ToArray(), StringComparer.Ordinal);
            Assert.All(original.Values, values => Assert.Equal(2, values.Length));
            var formats = new FileFormatManager([new JsonCatalogPlugin()]);
            var state = new OpenCatalogState();
            state.Attach(source);
            var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
                new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
                repositories.For<PluginDocument>());
            var host = new CatalogSaveHostApi(repositories, state, () => plugins, () => formats);
            var entries = await new CatalogApiAdapter(state).GetEntriesAsync();
            var planner = new SplitPlanner(host);
            var request = new SplitRequest
            {
                FormatId = "skycd-json",
                SourceName = "catalog",
                OutputFolder = workspace.GetPath("parts"),
                FileNamePattern = "part {n}.json",
                MaxEntriesPerPart = 1,
                MaxPartSizeBytes = 9999
            };
            var warnings = 0;
            Task<bool> Confirm(SplitDataLossPreview preview, bool accept)
            {
                warnings++;
                AssertCollisionWarning(preview.FormatLosses, "one", 2);
                return Task.FromResult(accept);
            }

            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                planner.SplitAsync(entries, request, preview => Confirm(preview, false)));
            Assert.Equal(1, warnings);
            Assert.False(Directory.Exists(request.OutputFolder));

            var completed = await planner.SplitAsync(entries, request, preview => Confirm(preview, true));
            Assert.Equal(2, warnings);
            Assert.Equal(2, completed.Parts.Count);
            for (var index = 0; index < completed.Parts.Count; index++)
            {
                await AssertKeptOriginalPairAsync(completed.Parts[index].Path, original[entries[index].Id][0]);
            }

            Assert.All(source.GetAll(), document => Assert.Equal(original[document.Id], document.Properties));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public async Task SaveAs_CsvReportsNameCollisionsAlongsideItsExistingPropertyLossWarning()
    {
        using var workspace = new TestWorkspace();
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            var path = workspace.GetPath("catalog.csv");
            var formats = new FileFormatManager([new CsvCatalogPlugin()]);
            var warnings = 0;
            var saved = await new CatalogSaveService(formats).SaveAsync(path, [MakeDocument("one")], [], preview =>
            {
                warnings++;
                Assert.Equal(2, preview.Items.Count);
                var collision = Assert.Single(preview.Items, item => item.Name == CatalogPropertyCollisionLoss.Field);
                Assert.Equal(1, collision.AffectedCount);
                var propertyLoss = Assert.Single(preview.Items, item =>
                    item.Name.StartsWith(FileFormatDataLossFields.PropertyKeyPrefix, StringComparison.Ordinal));
                Assert.Equal(1, propertyLoss.AffectedCount);
                return Task.FromResult(false);
            }, selectedFormatId: "skycd-csv");

            Assert.False(saved);
            Assert.Equal(1, warnings);
            Assert.False(File.Exists(path));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    private static CatalogDocument MakeDocument(string id) => new()
    {
        Id = id,
        Name = id,
        Properties = new PropertiesCollection { ["I"] = "uppercase", ["i"] = "lowercase" }
    };

    private static void AssertCollisionWarning(IReadOnlyList<FileFormatDataLossItem> warnings, string sample, int affected)
    {
        var item = Assert.Single(warnings);
        Assert.Equal(CatalogPropertyCollisionLoss.Field, item.Name);
        Assert.Equal(affected, item.AffectedCount);
        Assert.Contains(sample, item.Sample, StringComparison.Ordinal);
    }

    private static async Task AssertKeptOriginalPairAsync(string path, KeyValuePair<string, object?> original)
    {
        await using var stream = File.OpenRead(path);
        using var json = await JsonDocument.ParseAsync(stream);
        var row = Assert.Single(json.RootElement.GetProperty("payload").EnumerateArray());
        var property = Assert.Single(row.GetProperty("properties").EnumerateObject());
        Assert.Equal(original.Key, property.Name);
        Assert.Equal(original.Value, property.Value.GetString());
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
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
            var formats = new FileFormatManager([new AlternateJsonWriter()]);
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
    public void ExhaustedOlderReaderBudgetReportsUnverifiedEntriesSeparatelyFromKnownConflicts()
    {
        var unverified = new CatalogDocument
        {
            Id = "unchecked",
            Name = "Unchecked",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["Author"] = "value",
                ["Publisher"] = "value"
            })
        };
        var known = new CatalogDocument
        {
            Id = "known",
            Name = "Known",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["Rating"] = "3",
                ["rating"] = "4"
            })
        };

        var exact = CatalogPropertyCollisionLoss.Assess([unverified, known],
            preservesExactNames: true, comparisonsRemaining: 0);
        Assert.Collection(exact, collision =>
        {
            Assert.Equal(CatalogPropertyCollisionLoss.OlderReaderField, collision.Name);
            Assert.Equal(1, collision.AffectedCount);
            Assert.Contains("Known", collision.Sample);
        }, uncheckedEntries =>
        {
            Assert.Equal(CatalogPropertyCollisionLoss.OlderReaderUncheckedField, uncheckedEntries.Name);
            Assert.Equal(1, uncheckedEntries.AffectedCount);
            Assert.Null(uncheckedEntries.Sample);
        });

        var lossy = Assert.Single(CatalogPropertyCollisionLoss.Assess([unverified, known],
            preservesExactNames: false, comparisonsRemaining: 0));
        Assert.Equal(CatalogPropertyCollisionLoss.Field, lossy.Name);
        Assert.Equal(1, lossy.AffectedCount);
    }

    [Fact]
    public async Task ExactWriterWarnsWhenAnOlderReaderInAnotherCultureWouldMergePropertyNames()
    {
        using var workspace = new TestWorkspace();
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            const string dotlessI = "ı";
            Assert.False(StringComparer.CurrentCultureIgnoreCase.Equals("I", dotlessI));
            Assert.False(StringComparer.OrdinalIgnoreCase.Equals("I", dotlessI));
            Assert.True(StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), true).Equals("I", dotlessI));

            var document = new CatalogDocument
            {
                Id = "entry",
                Name = "Report",
                Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["I"] = "uppercase",
                    [dotlessI] = "dotless"
                })
            };
            var formats = new FileFormatManager([new JsonCatalogPlugin()]);
            var savePath = workspace.GetPath("catalog.json");
            var saveWarnings = 0;
            Assert.True(await new CatalogSaveService(formats).SaveAsync(savePath, [document], [], preview =>
            {
                saveWarnings++;
                return Confirm(preview.Items);
            }, selectedFormatId: "skycd-json"));
            Assert.Equal(1, saveWarnings);

            using var database = new DatabaseManager();
            using var connection = database.Connect("default", workspace.GetPath("source"));
            var repositories = new RepositoryManager(database);
            var source = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
            source.Save(document.Id, document);
            var state = new OpenCatalogState();
            state.Attach(source);
            var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
                new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
                repositories.For<PluginDocument>());
            var host = new CatalogSaveHostApi(repositories, state, () => plugins, () => formats);
            var entries = await new CatalogApiAdapter(state).GetEntriesAsync();
            var splitWarnings = 0;
            var split = await new SplitPlanner(host).SplitAsync(entries, new SplitRequest
            {
                FormatId = "skycd-json",
                SourceName = "catalog",
                OutputFolder = workspace.GetPath("parts"),
                FileNamePattern = "part {n}.json",
                MaxEntriesPerPart = 1
            }, preview =>
            {
                splitWarnings++;
                return Confirm(preview.FormatLosses);
            });
            Assert.Equal(1, splitWarnings);

            foreach (var path in new[] { savePath, Assert.Single(split.Parts).Path })
            {
                var documents = await new CatalogLoadService(formats).LoadWithFormatAsync(path,
                    (payload, resolved, _) => Views.MainWindow.ExtractCatalogEntriesForFormat(payload, resolved,
                        () => throw new InvalidOperationException("The exact writer should preserve both values.")),
                    new Progress<int>());
                var reopened = Assert.Single(documents).Properties;
                Assert.Equal(2, reopened.Count);
                Assert.Equal("uppercase", reopened["I"]);
                Assert.Equal("dotless", reopened[dotlessI]);
            }

            static Task<bool> Confirm(IReadOnlyList<FileFormatDataLossItem> items)
            {
                var warning = Assert.Single(items);
                Assert.Equal(CatalogPropertyCollisionLoss.OlderReaderField, warning.Name);
                Assert.Equal(1, warning.AffectedCount);
                Assert.Contains("Report", warning.Sample);
                Assert.Contains("I", warning.Sample);
                Assert.Contains(dotlessI, warning.Sample);
                return Task.FromResult(true);
            }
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
            var formats = new FileFormatManager([new AlternateJsonWriter()]);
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

    private sealed class AlternateJsonWriter : IFileFormatPluginCapability, IDataLossAwareFileFormatCapability
    {
        private readonly JsonCatalogPlugin writer = new();

        public FileFormatDescriptor SupportedFormat => writer.SupportedFormat;

        public bool PreservesCatalogScope => writer.PreservesCatalogScope;

        public FileFormatDataLossAssessment AssessDataLoss(FileFormatDataLossRequest request) =>
            writer.AssessDataLoss(request);

        public Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
            CancellationToken cancellationToken = default) => writer.ReadAsync(request, cancellationToken);

        public Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
            CancellationToken cancellationToken = default) => writer.WriteAsync(request, cancellationToken);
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

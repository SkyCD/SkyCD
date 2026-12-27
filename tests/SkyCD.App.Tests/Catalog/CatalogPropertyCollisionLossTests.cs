using SkyCD.Plugin.Runtime.Hosting;
using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using SkyCD.Core.Catalog.FileFormats;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using static SkyCD.App.Tests.DataLossFixture;
using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.SDK.Database.Catalog;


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
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Sample.CatalogFixture;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.TestFixtures;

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

            Assert.False(await saver.SaveAsync(path, [document], new FileFormatDataLossCollection(), preview =>
            {
                AssertCollisionWarning(preview.Items, "one", 1);
                return Task.FromResult(false);
            }, selectedFormatId: "skycd-json"));
            Assert.Equal("previous file", await File.ReadAllTextAsync(path));

            Assert.False(await saver.SaveAsync(path, [document], new FileFormatDataLossCollection(), confirmLoss: null, selectedFormatId: "skycd-json"));
            Assert.Equal("previous file", await File.ReadAllTextAsync(path));

            Assert.True(await saver.SaveAsync(path, [document], new FileFormatDataLossCollection(), preview =>
            {
                AssertCollisionWarning(preview.Items, "one", 1);
                return Task.FromResult(true);
            }, selectedFormatId: "skycd-json"));

            await AssertKeptOriginalPairsAsync(path, original);
            Assert.Equal(original, document.Properties);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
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
            var formats = new FileFormatManager([LegacyAscdReaderFixture.CreateReader()]);
            var savePath = workspace.GetPath("catalog.ascd");
            var saveWarnings = 0;
            Assert.True(await new CatalogSaveService(formats).SaveAsync(savePath, [document], new FileFormatDataLossCollection(), preview =>
            {
                saveWarnings++;
                AssertWarning(preview.Items);
                return Task.FromResult(true);
            }, selectedFormatId: "advanced-skycd"));
            Assert.Equal(1, saveWarnings);

            using var database = new DatabaseManager();
            using var connection = database.Connect("default", workspace.GetPath("source"));
            var repositories = new RepositoryManager(database);
            var source = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
            source.Save(document.Id, document);
            var state = new OpenCatalogState();
            state.Attach(source);
            var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
                new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options), new DiscoveredPluginFactory(),
                repositories.For<PluginDocument>());
            var host = new CatalogSaveHostApi(repositories, state, () => plugins, () => formats);
            using var catalogHost = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
                (_, exception) => throw exception, catalogDatabases: database);
            var catalogService = catalogHost.ForPlugin("writer-test");
            using var catalog = catalogService.Active;
            var partPath = workspace.GetPath("catalog-part.ascd");
            var writer = host.FileFormats.GetWriter("advanced-skycd");
            AssertWarning(await writer.AssessDataLossAsync(Path.GetFileName(partPath), catalog));
            Assert.False(File.Exists(partPath));
            await writer.WriteAsync(partPath, catalog);

            foreach (var path in new[] { savePath, partPath })
            {
                var documents = await new CatalogLoadService(formats).LoadWithFormatAsync(path,
                    (payload, resolved, _) => CatalogImport.ExtractCatalogEntriesForFormat(payload, resolved,
                        () => throw new InvalidOperationException("The exact writer should preserve both values.")),
                    new Progress<int>());
                var reopened = Assert.Single(documents).Properties;
                Assert.Equal(2, reopened.Count);
                Assert.Equal("uppercase", reopened["I"]);
                Assert.Equal("dotless", reopened[dotlessI]);
            }

            static void AssertWarning(FileFormatDataLossCollection items)
            {
                Assert.Equal(1, items.CustomReasonCounts.Values.Single(count => count > 0));
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public async Task Writer_WarnsForEachPartWithoutMutatingTheSource()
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
                new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options), new DiscoveredPluginFactory(),
                repositories.For<PluginDocument>());
            var host = new CatalogSaveHostApi(repositories, state, () => plugins, () => formats);
            using var catalogHost = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
                (_, exception) => throw exception, catalogDatabases: database);
            var catalogService = catalogHost.ForPlugin("writer-test");
            using var catalog = catalogService.Active;
            var entries = await catalog.Items.GetAll().ToArrayAsync();
            Assert.Equal(2, entries.Length);
            var writer = host.FileFormats.GetWriter("skycd-json");
            foreach (var entry in entries)
            {
                var path = workspace.GetPath(entry.Id + ".json");
                using var part = catalogService.CreateTemporary();
                await part.Items.ReplaceAsync(new[] { entry }.ToAsyncEnumerable());
                AssertCollisionWarning(await writer.AssessDataLossAsync(Path.GetFileName(path), part), entry.Id, 1);
                Assert.False(File.Exists(path));
                await writer.WriteAsync(path, part);
                await AssertKeptOriginalPairsAsync(path, original[entry.Id]);
            }

            Assert.All(source.GetAll(), document => Assert.Equal(original[document.Id], document.Properties));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    private sealed class AlternateJsonWriter : IFileWriterCapability
    {
        private readonly JsonWriterFixture writer = new();

        public FileFormatDescriptor SupportedFormat => writer.SupportedFormat with { CanRead = true };

        public Task<FileFormatDataLossCollection> AssessDataLossAsync(string fileName,
            ICatalog catalog, CancellationToken cancellationToken = default) =>
            writer.AssessDataLossAsync(fileName, catalog, cancellationToken);

        public Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken) =>
            writer.WriteAsync(destinationPath, catalog, cancellationToken);
    }

    private static CatalogDocument MakeDocument(string id) => new()
    {
        Id = id,
        Name = id,
        Properties = new PropertiesCollection { ["I"] = "uppercase", ["i"] = "lowercase" }
    };

    private static void AssertCollisionWarning(FileFormatDataLossCollection warnings, string sample, int affected)
    {
        Assert.Equal(affected, warnings.CustomReasonCounts.Values.Single(count => count > 0));
    }

    private static async Task AssertKeptOriginalPairsAsync(string path, IReadOnlyList<KeyValuePair<string, object?>> original)
    {
        await using var stream = File.OpenRead(path);
        using var json = await JsonDocument.ParseAsync(stream);
        var row = Assert.Single(json.RootElement.GetProperty("payload").EnumerateArray());
        var properties = row.GetProperty("properties");
        Assert.Equal(original.Count, properties.EnumerateObject().Count());
        foreach (var (name, value) in original)
        {
            Assert.Equal(value, properties.GetProperty(name).GetString());
        }
    }
}

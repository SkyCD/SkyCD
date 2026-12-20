using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App.PluginHost;
using SkyCD.Core.Catalog;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Plugin.Sample.CatalogFixture;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Services;
using SkyCD.TestSupport;
using Xunit;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using SkyCD.SDK.Models;

namespace SkyCD.App.Tests;

public sealed class GenericCatalogPropertyModelTests : IDisposable
{
    private const string FormatId = "skycd-json";
    private const string LoanKey = "plugin.loan";
    private const string HookKey = "plugin.hook";
    private const string BothFailKey = "plugin.broken";
    private const string ThrowingWriteKey = "plugin.throwing-write";
    private const string NullOutKey = "plugin.null-out";

    public GenericCatalogPropertyModelTests()
    {
        CatalogPropertyModelRegistry.SetPluginModels([], []);
        HookModel.Reset();
        NullOutHookModel.Reset();
    }

    public void Dispose()
    {
        CatalogPropertyModelRegistry.SetPluginModels([], []);
        CatalogPropertyProtection.CatalogPassword = null;
        CatalogPropertyProtection.DefaultPassword = null;
        CatalogPropertyProtection.NextSavePassword = null;
    }

    [Fact]
    public void PluginModelHydratesAndKeepsUnknownFieldsAcrossRepositoryRoundTrip()
    {
        CatalogPropertyModelRegistry.SetPluginModels([new(LoanKey, typeof(LoanModel))]);
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repository = (CatalogDocumentRepository)new RepositoryManager(manager).For<CatalogDocument>();
        var rawLoan = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["borrower"] = "Alice",
            ["since"] = "2026-01-01",
            ["secret"] = "keep-me",
            ["legacyExtra"] = new Dictionary<string, object?>
            {
                ["tier"] = 2L,
                ["flags"] = new List<object?> { "a", 3L }
            }
        };
        var document = RawDocument("entry", LoanKey, rawLoan);

        var loan = Assert.IsType<LoanModel>(document.Properties[LoanKey]);
        Assert.Equal("Alice", loan.Borrower);
        Assert.Equal("2026-01-01", loan.Since);
        Assert.Empty(document.Properties.MalformedTypedPropertyKeys);
        Assert.True(document.Properties.TryGetOriginalStoredValue(LoanKey, out var original));
        Assert.True(Assert.IsType<Dictionary<string, object?>>(original).ContainsKey("legacyExtra"));

        document.Properties[LoanKey] = new LoanModel
        {
            Borrower = "Bob",
            Since = "2026-02-02",
            Secret = "new-secret"
        };
        repository.Save(document.Id, document);

        using (var stored = repository.Collection.GetDocument(document.Id))
        {
            var properties = stored!.GetDictionary(nameof(CatalogDocument.Properties))!;
            var graph = Assert.IsType<Dictionary<string, object?>>(
                CatalogItemProjection.NormalizeStorageContainers(properties.GetValue(LoanKey), 0));
            Assert.Equal("Bob", graph["borrower"]);
            Assert.Equal("2026-02-02", graph["since"]);
            Assert.Equal("new-secret", graph["secret"]);
            var extra = Assert.IsType<Dictionary<string, object?>>(graph["legacyExtra"]);
            Assert.Equal(2L, extra["tier"]);
            Assert.Equal(new object?[] { "a", 3L }, Assert.IsAssignableFrom<IEnumerable<object?>>(extra["flags"]));
        }

        repository.InvalidateSnapshot();
        var reopened = repository.Get(document.Id)!;
        var hydrated = Assert.IsType<LoanModel>(reopened.Properties[LoanKey]);
        Assert.Equal("Bob", hydrated.Borrower);
        Assert.True(reopened.Properties.TryGetOriginalStoredValue(LoanKey, out var baseline));
        Assert.True(Assert.IsType<Dictionary<string, object?>>(baseline).ContainsKey("legacyExtra"));
    }

    [Fact]
    public void LiveSourceConfigurationIsFirstBuiltInRegistrationAndPreservesRawDictionaries()
    {
        var registrations = CatalogPropertyModelRegistry.Registrations;
        Assert.Equal(KnownPropertyKeys.LiveSourceConfiguration, registrations.Keys.First());
        Assert.Equal(typeof(ILiveSourceConfigurationModel),
            registrations[KnownPropertyKeys.LiveSourceConfiguration]);
        Assert.Empty(CatalogPropertyModelRegistry.CatalogRegistrations);

        var raw = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["isEnabled"] = true,
            ["filter"] = "documents"
        };
        var document = RawDocument("source", KnownPropertyKeys.LiveSourceConfiguration, raw);

        var preserved = Assert.IsType<Dictionary<string, object?>>(
            document.Properties[KnownPropertyKeys.LiveSourceConfiguration]);
        Assert.Equal(true, preserved["isEnabled"]);
        Assert.Equal("documents", preserved["filter"]);
        Assert.False(CatalogPropertyModelRegistry.TryConvertProperty(
            KnownPropertyKeys.LiveSourceConfiguration, raw, out _));
        Assert.Empty(document.Properties.MalformedTypedPropertyKeys);
    }

    [Fact]
    public void LiveSourceConfigurationModelSerializesGenericallyAndPreservesUnknownBaselineFields()
    {
        var baseline = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["isEnabled"] = false,
            ["legacy"] = 7L
        };
        var model = new TestLiveSourceConfiguration
        {
            IsEnabled = true,
            Filter = "documents"
        };

        Assert.True(CatalogPropertyModelRegistry.TrySerializeModel(
            KnownPropertyKeys.LiveSourceConfiguration, model, hasStoredBaseline: true,
            storedBaseline: baseline, out var serialized));
        var graph = Assert.IsType<Dictionary<string, object?>>(serialized);
        Assert.Equal(true, graph["isEnabled"]);
        Assert.Equal("documents", graph["filter"]);
        Assert.Equal(7L, graph["legacy"]);
    }

    [Fact]
    public void PluginProviderRegistrationHydratesModelsAndDisabledPluginsPreserveRawValues()
    {
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repository = (CatalogDocumentRepository)new RepositoryManager(manager).For<CatalogDocument>();
        var rawLoan = RawLoan("Alice", "2026-01-01", "keep-me");
        repository.Save("entry", RawDocument("entry", LoanKey, rawLoan));

        using (var container = new Container())
        {
            container.RegisterInstance(new PluginConfigurationStore(null!));
            PluginServiceRegistrator.RegisterServices(container, [Plugin(LoanKey)]);
            Assert.Equal(typeof(LoanModel), CatalogPropertyModelRegistry.Registrations[LoanKey]);

            repository.InvalidateSnapshot();
            var hydrated = Assert.IsType<LoanModel>(
                repository.Get("entry")!.Properties[LoanKey]);
            Assert.Equal("Alice", hydrated.Borrower);
            Assert.Equal("keep-me", hydrated.Secret);
        }

        using (var disabled = new Container())
        {
            disabled.RegisterInstance(new PluginConfigurationStore(null!));
            PluginServiceRegistrator.RegisterServices(disabled, []);
            Assert.False(CatalogPropertyModelRegistry.Registrations.ContainsKey(LoanKey));

            repository.InvalidateSnapshot();
            var preserved = repository.Get("entry")!;
            var graph = Assert.IsType<Dictionary<string, object?>>(
                CatalogItemProjection.NormalizeStorageContainers(preserved.Properties[LoanKey], 0));
            Assert.Equal("Alice", graph["borrower"]);
            Assert.Equal("keep-me", graph["secret"]);
            Assert.Equal("keep", graph["legacyExtra"]);
            Assert.Empty(preserved.Properties.MalformedTypedPropertyKeys);
        }

        using (var reenabled = new Container())
        {
            reenabled.RegisterInstance(new PluginConfigurationStore(null!));
            PluginServiceRegistrator.RegisterServices(reenabled, [Plugin(LoanKey)]);
            repository.InvalidateSnapshot();
            var hydratedAgain = Assert.IsType<LoanModel>(repository.Get("entry")!.Properties[LoanKey]);
            Assert.Equal("Alice", hydratedAgain.Borrower);
        }
    }

    [Fact]
    public void DuplicatePluginPropertyModelsKeepOnlyOneHandlerPerPropertyName()
    {
        using var container = new Container();
        container.RegisterInstance(new PluginConfigurationStore(null!));
        PluginServiceRegistrator.RegisterServices(container,
        [
            Plugin(LoanKey, "fixture.loans", typeof(LoanModel)),
            Plugin(LoanKey, "fixture.other", typeof(HookModel))
        ]);

        Assert.Equal(typeof(LoanModel), CatalogPropertyModelRegistry.Registrations[LoanKey]);
    }

    [Fact]
    public void PluginModelSerializesAsStandardGraphAndPreservesUnknownBaselineFields()
    {
        CatalogPropertyModelRegistry.SetPluginModels([new(LoanKey, typeof(LoanModel))]);
        var rawLoan = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["Borrower"] = "Alice",
            ["Since"] = "2026-01-01",
            ["legacyExtra"] = new Dictionary<string, object?> { ["tier"] = 2L },
            ["skycd.unknown"] = true
        };
        var document = new CatalogDocument
        {
            Id = "entry",
            Name = "Entry",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [LoanKey] = rawLoan
            })
        };
        var loan = Assert.IsType<LoanModel>(document.Properties[LoanKey]);
        Assert.Equal("Alice", loan.Borrower);
        loan.Borrower = "Bob";
        loan.Since = "2026-02-02";

        var serialized = CatalogPropertyModelRegistry.SerializeCollectionForStorage(document.Properties);
        var loanGraph = Assert.IsType<Dictionary<string, object?>>(
            CatalogItemProjection.NormalizeStorageContainers(serialized[LoanKey], 0));
        Assert.Equal("Bob", loanGraph["borrower"]);
        Assert.Equal("2026-02-02", loanGraph["since"]);
        Assert.DoesNotContain("Borrower", loanGraph.Keys);
        Assert.Equal(true, loanGraph["skycd.unknown"]);
        Assert.Equal(2L, Assert.IsType<Dictionary<string, object?>>(loanGraph["legacyExtra"])["tier"]);
    }

    [Fact]
    public void TryParseHookReceivesNormalizedGraphAndFallsBackToStandardDeserialization()
    {
        CatalogPropertyModelRegistry.SetPluginModels(
        [
            new(HookKey, typeof(HookModel)),
            new(NullOutKey, typeof(NullOutHookModel)),
            new(BothFailKey, typeof(BothFailModel))
        ]);
        using var json = JsonDocument.Parse("""{"value":"hook:abc","extra":"keep"}""");
        var document = new CatalogDocument
        {
            Id = "hook",
            Name = "Hook",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [HookKey] = json.RootElement.Clone()
            })
        };

        Assert.Equal(1, HookModel.Calls);
        var storedGraph = Assert.IsType<Dictionary<string, object?>>(HookModel.LastStored);
        Assert.Equal("hook:abc", storedGraph["value"]);
        Assert.Equal("keep", storedGraph["extra"]);
        var model = Assert.IsType<HookModel>(document.Properties[HookKey]);
        Assert.Equal("ABC", model.Value);

        var serialized = CatalogPropertyModelRegistry.SerializeCollectionForStorage(document.Properties);
        var graph = Assert.IsType<Dictionary<string, object?>>(serialized[HookKey]);
        Assert.Equal("ABC", graph["value"]);
        Assert.Equal("keep", graph["extra"]);

        var fallbackDocument = new CatalogDocument
        {
            Id = "fallback",
            Name = "Fallback",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [HookKey] = new Dictionary<string, object?> { ["value"] = "standard" }
            })
        };
        Assert.Equal("standard", Assert.IsType<HookModel>(fallbackDocument.Properties[HookKey]).Value);

        var throwingDocument = new CatalogDocument
        {
            Id = "throwing",
            Name = "Throwing",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [HookKey] = new Dictionary<string, object?>
                {
                    ["value"] = "standard-after-throw",
                    ["throwHook"] = true
                }
            })
        };
        Assert.Equal("standard-after-throw",
            Assert.IsType<HookModel>(throwingDocument.Properties[HookKey]).Value);

        var nullOutDocument = new CatalogDocument
        {
            Id = "null-out",
            Name = "Null out",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [NullOutKey] = new Dictionary<string, object?> { ["value"] = "standard-after-null" }
            })
        };
        Assert.Equal(1, NullOutHookModel.Calls);
        Assert.Equal("standard-after-null",
            Assert.IsType<NullOutHookModel>(nullOutDocument.Properties[NullOutKey]).Value);

        var malformedDocument = new CatalogDocument
        {
            Id = "malformed",
            Name = "Malformed",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [BothFailKey] = "not-a-model",
                ["raw"] = new Dictionary<string, object?> { ["value"] = 1L }
            })
        };
        Assert.Equal("not-a-model", malformedDocument.Properties[BothFailKey]);
        Assert.Equal(["plugin.broken"], malformedDocument.Properties.MalformedTypedPropertyKeys);
        Assert.IsNotType<BothFailModel>(malformedDocument.Properties[BothFailKey]);
    }

    [Fact]
    public void EncryptedAndUnregisteredValuesArePreservedWithoutBeingMarkedMalformed()
    {
        CatalogPropertyModelRegistry.SetPluginModels([new(LoanKey, typeof(LoanModel))]);
        const string protectedValue = "skycd:protected:v1:abc";
        var wholeEncrypted = new CatalogDocument
        {
            Id = "whole",
            Name = "Whole",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [LoanKey] = protectedValue
            })
        };
        Assert.Equal(protectedValue, wholeEncrypted.Properties[LoanKey]);
        Assert.Empty(wholeEncrypted.Properties.MalformedTypedPropertyKeys);

        var nestedEncrypted = new CatalogDocument
        {
            Id = "nested",
            Name = "Nested",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [LoanKey] = new Dictionary<string, object?>
                {
                    ["borrower"] = "Alice",
                    ["secret"] = protectedValue
                },
                ["plugin.unregistered"] = new Dictionary<string, object?> { ["x"] = 1L }
            })
        };
        var rawLoan = Assert.IsType<Dictionary<string, object?>>(nestedEncrypted.Properties[LoanKey]);
        Assert.Equal(protectedValue, rawLoan["secret"]);
        var unregistered = Assert.IsType<Dictionary<string, object?>>(nestedEncrypted.Properties["plugin.unregistered"]);
        Assert.Equal(1L, unregistered["x"]);
        Assert.Empty(nestedEncrypted.Properties.MalformedTypedPropertyKeys);
    }

    [Fact]
    public void SerializationFailureFallsBackToStoredBaselineGraph()
    {
        CatalogPropertyModelRegistry.SetPluginModels(
            [new(ThrowingWriteKey, typeof(ThrowingGetterModel))]);
        var raw = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["value"] = "original",
            ["legacy"] = 1L
        };
        var document = new CatalogDocument
        {
            Id = "entry",
            Name = "Entry",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [ThrowingWriteKey] = raw
            })
        };
        Assert.IsType<ThrowingGetterModel>(document.Properties[ThrowingWriteKey]);

        var serialized = CatalogPropertyModelRegistry.SerializeCollectionForStorage(document.Properties);
        var graph = Assert.IsType<Dictionary<string, object?>>(serialized[ThrowingWriteKey]);
        Assert.Equal("original", graph["value"]);
        Assert.Equal(1L, graph["legacy"]);
    }

    [Fact]
    public void PropertiesCollectionMetadataSurvivesCopyAndFollowsKeyPresence()
    {
        CatalogPropertyModelRegistry.SetPluginModels(
        [
            new(HookKey, typeof(HookModel)),
            new(BothFailKey, typeof(BothFailModel)),
            new("plugin.broken-second", typeof(BothFailModel))
        ]);
        var document = new CatalogDocument
        {
            Id = "entry",
            Name = "Entry",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [HookKey] = new Dictionary<string, object?>
                {
                    ["value"] = "hook:abc",
                    ["extra"] = "keep"
                },
                [BothFailKey] = "broken",
                ["plugin.broken-second"] = 42L
            })
        };
        var copy = new PropertiesCollection(document.Properties);
        Assert.Equal(["plugin.broken", "plugin.broken-second"], copy.MalformedTypedPropertyKeys);
        Assert.Equal("broken", copy[BothFailKey]);

        copy[HookKey] = new HookModel { Value = "changed" };
        Assert.True(copy.TryGetOriginalStoredValue(HookKey, out var hookBaseline));
        Assert.Equal("keep", Assert.IsType<Dictionary<string, object?>>(hookBaseline)["extra"]);
        Assert.Contains(BothFailKey, copy.MalformedTypedPropertyKeys);

        copy[HookKey] = "plain";
        Assert.True(copy.TryGetOriginalStoredValue(HookKey, out var retainedBaseline));
        Assert.Equal("keep", Assert.IsType<Dictionary<string, object?>>(retainedBaseline)["extra"]);

        Assert.True(copy.Remove(BothFailKey));
        Assert.Equal(["plugin.broken-second"], copy.MalformedTypedPropertyKeys);
        Assert.False(copy.ContainsKey(BothFailKey));
        Assert.False(copy.TryGetOriginalStoredValue(BothFailKey, out _));

        copy["plugin.broken-second"] = "plain";
        Assert.Equal(["plugin.broken-second"], copy.MalformedTypedPropertyKeys);
        Assert.False(copy.TryGetOriginalStoredValue("plugin.broken-second", out _));

        copy.Add("extra", "value");
        copy.Remove("extra");
        copy.Clear();
        Assert.Empty(copy.MalformedTypedPropertyKeys);
        Assert.False(copy.TryGetOriginalStoredValue(HookKey, out _));
        Assert.Empty(copy);
    }

    [Fact]
    public void ImportReportsMalformedKeysBeforeReplacementAndPreservesRawValues()
    {
        CatalogPropertyModelRegistry.SetPluginModels(
        [
            new(BothFailKey, typeof(BothFailModel)),
            new(LoanKey, typeof(LoanModel))
        ]);
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(manager);
        var repository = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        using var payload = JsonDocument.Parse("""
            {
              "schemaVersion": "skycd.catalog.v1",
              "payload": [{
                "id": "entry",
                "name": "Entry",
                "kind": "File",
                "properties": {
                  "plugin.broken": "not-a-model",
                  "plugin.loan": {
                    "borrower": "Alice",
                    "since": "2026-01-01",
                    "legacyExtra": "keep-loan"
                  }
                }
              }]
            }
            """);
        var reported = new List<string>();
        var reportedBeforeReplace = false;

        CatalogImport.ReplaceContents(repositories, payload.RootElement.GetProperty("payload"), FormatId, () => { },
            beforeReplace: _ =>
            {
                Assert.Equal([BothFailKey], reported);
                reportedBeforeReplace = true;
            },
            reportMalformedTypedProperty: key => reported.Add(key));

        Assert.True(reportedBeforeReplace);
        Assert.Equal([BothFailKey], reported);
        var saved = repository.Get("entry")!;
        Assert.Equal("not-a-model", saved.Properties[BothFailKey]);
        Assert.Equal([BothFailKey], saved.Properties.MalformedTypedPropertyKeys);
        var loan = Assert.IsType<LoanModel>(saved.Properties[LoanKey]);
        Assert.Equal("Alice", loan.Borrower);
        Assert.Equal("2026-01-01", loan.Since);
        Assert.True(saved.Properties.TryGetOriginalStoredValue(LoanKey, out var loanBaseline));
        Assert.Equal("keep-loan",
            Assert.IsType<Dictionary<string, object?>>(loanBaseline)["legacyExtra"]);
    }

    [Fact]
    public async Task MalformedTypedPropertiesAreReportedAsDataLossAndSavedRawWhenConfirmed()
    {
        CatalogPropertyModelRegistry.SetPluginModels(
        [
            new(BothFailKey, typeof(BothFailModel)),
            new("plugin.broken-second", typeof(BothFailModel))
        ]);
        var first = MalformedDocument("first", "First", new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [BothFailKey] = "broken",
            ["plugin.broken-second"] = 42L,
            ["good"] = "kept"
        });
        var second = MalformedDocument("second", "Second", new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [BothFailKey] = "also-broken"
        });

        var loss = CatalogWritePreparation.TypedPropertyLoss([first, second]);
        Assert.Collection(loss,
            item =>
            {
                Assert.Equal(FileFormatDataLossCategories.Entries, item.Category);
                Assert.Equal("property:plugin.broken", item.Name);
                Assert.Equal(2, item.AffectedCount);
                Assert.Equal("First", item.Sample);
            },
            item =>
            {
                Assert.Equal(FileFormatDataLossCategories.Entries, item.Category);
                Assert.Equal("property:plugin.broken-second", item.Name);
                Assert.Equal(1, item.AffectedCount);
                Assert.Equal("First", item.Sample);
            });

        var existing = new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
            "property:plugin.broken", 9, "Existing");
        var deduped = CatalogWritePreparation.AddMalformedTypedPropertyLoss([existing], [first, second]);
        Assert.Collection(deduped,
            item =>
            {
                Assert.Equal(existing.Name, item.Name);
                Assert.Equal(9, item.AffectedCount);
            },
            item => Assert.Equal("property:plugin.broken-second", item.Name));

        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("catalog.json", "previous");
        var formats = new FileFormatManager([new SaveJsonWriter()]);
        var saver = new CatalogSaveService(formats);
        Assert.False(await saver.SaveAsync(path, [first, second], [], preview =>
        {
            Assert.Equal(["property:plugin.broken", "property:plugin.broken-second"],
                preview.Items.Where(item => item.Name.StartsWith("property:", StringComparison.Ordinal))
                    .Select(item => item.Name));
            return Task.FromResult(false);
        }, selectedFormatId: FormatId));
        Assert.Equal("previous", await File.ReadAllTextAsync(path));

        Assert.True(await saver.SaveAsync(path, [first, second], [], preview =>
        {
            Assert.Contains(preview.Items, item => item.Name == "property:plugin.broken");
            return Task.FromResult(true);
        }, selectedFormatId: FormatId));
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        var rows = json.RootElement.GetProperty("payload").EnumerateArray().ToArray();
        Assert.Equal(2, rows.Length);
        var firstProperties = rows.Single(row => row.GetProperty("id").GetString() == "first").GetProperty("properties");
        Assert.Equal("broken", firstProperties.GetProperty(BothFailKey).GetString());
        Assert.Equal(42L, firstProperties.GetProperty("plugin.broken-second").GetInt64());
        Assert.Equal("kept", firstProperties.GetProperty("good").GetString());
    }

    [Fact]
    public async Task CatalogWriterAssessmentIncludesMalformedTypedPropertiesAndTempCatalogKeepsUnknownFields()
    {
        CatalogPropertyModelRegistry.SetPluginModels(
        [
            new(LoanKey, typeof(LoanModel)),
            new(BothFailKey, typeof(BothFailModel))
        ]);
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var repository = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        var entry = RawDocument("entry", LoanKey, RawLoan("Alice", "2026-01-01", "keep-me"));
        repository.Save(entry.Id, entry);
        repository.Save("bad", MalformedDocument("bad", "Bad", new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [BothFailKey] = "not-a-model"
        }));
        var state = new OpenCatalogState();
        state.Attach(repository);
        using var catalogHost = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: databaseManager);
        var service = catalogHost.ForPlugin("typed-test");
        var formats = new FileFormatManager([new JsonWriterFixture()]);
        var plugins = new PluginManager(NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance), new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var writer = new CatalogSaveHostApi(repositories, state, () => plugins, () => formats)
            .FileFormats.GetWriter(FormatId);

        using var active = service.Active;
        var losses = await writer.AssessDataLossAsync("part.json", active);
        var malformedLoss = Assert.Single(losses, item => item.Name == "property:" + BothFailKey);
        Assert.Equal(1, malformedLoss.AffectedCount);
        Assert.Equal("Bad", malformedLoss.Sample);
        var activeExport = workspace.GetPath("active.json");
        await writer.WriteAsync(activeExport, active);
        AssertTypedJson(activeExport);

        using var part = service.CreateTemporary();
        await part.Items.ReplaceAsync(active.Items.GetAll());
        var partExport = workspace.GetPath("part.json");
        await writer.WriteAsync(partExport, part);
        AssertTypedJson(partExport);

        static void AssertTypedJson(string path)
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            var rows = json.RootElement.GetProperty("payload").EnumerateArray().ToArray();
            var entryRow = rows.Single(row => row.GetProperty("id").GetString() == "entry");
            var properties = entryRow.GetProperty("properties");
            var loan = properties.GetProperty(LoanKey);
            Assert.Equal(JsonValueKind.Object, loan.ValueKind);
            Assert.Equal("Alice", loan.GetProperty("borrower").GetString());
            Assert.Equal("2026-01-01", loan.GetProperty("since").GetString());
            Assert.Equal("keep", loan.GetProperty("legacyExtra").GetString());
            var bad = rows.Single(row => row.GetProperty("id").GetString() == "bad").GetProperty("properties");
            Assert.Equal("not-a-model", bad.GetProperty(BothFailKey).GetString());
        }
    }

    [Fact]
    public async Task ExportAndImportRoundTripPluginModelAsObjectWithoutHookDependentSerialization()
    {
        CatalogPropertyModelRegistry.SetPluginModels([new(LoanKey, typeof(LoanModel))]);
        using var workspace = new TestWorkspace();
        var document = new CatalogDocument
        {
            Id = "entry",
            Name = "Entry",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [LoanKey] = RawLoan("Alice", "2026-01-01", "keep-me")
            })
        };
        var loan = Assert.IsType<LoanModel>(document.Properties[LoanKey]);
        loan.Borrower = "Bob";
        var path = workspace.GetPath("export.json");
        await new CatalogSaveService(new FileFormatManager([new JsonWriterFixture()]))
            .ExportAsync(path, FormatId, [document], []);

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        var exported = Assert.Single(json.RootElement.GetProperty("payload").EnumerateArray())
            .GetProperty("properties").GetProperty(LoanKey);
        Assert.Equal(JsonValueKind.Object, exported.ValueKind);
        Assert.Equal("Bob", exported.GetProperty("borrower").GetString());
        Assert.Equal("2026-01-01", exported.GetProperty("since").GetString());
        Assert.DoesNotContain("hook", exported.GetRawText(), StringComparison.OrdinalIgnoreCase);

        var import = new CatalogFileImport(
            [new CatalogItem("entry", "Entry", CatalogItemKind.File)
            {
                Properties = new SkyCD.SDK.Properties.PropertiesCollection
                {
                    [LoanKey] = exported.Clone()
                }
            }],
            new Dictionary<string, JsonElement>());
        var imported = Assert.Single(CatalogImport.ExtractCatalogEntriesForFormat(
            import, FormatId, () => { }));
        var importedLoan = Assert.IsType<LoanModel>(imported.Properties[LoanKey]);
        Assert.Equal("Bob", importedLoan.Borrower);
        Assert.Equal("2026-01-01", importedLoan.Since);
    }

    [Fact]
    public void ProtectingRegisteredModelPreservesUnknownFieldsAndEncryptsNestedSecrets()
    {
        CatalogPropertyModelRegistry.SetPluginModels([new(LoanKey, typeof(LoanModel))]);
        var document = RawDocument("entry", LoanKey, RawLoan("Alice", "2026-01-01", "top-secret"));
        var formats = new FileFormatManager([new JsonWriterFixture()],
            secretPropertyProviders: [new SecretProvider(LoanKey + ".secret")],
            protectionPassword: () => "catalog-password");
        var protectedDocument = formats.ProtectForStorage(document);

        var graph = Assert.IsType<Dictionary<string, object?>>(
            CatalogItemProjection.NormalizeStorageContainers(protectedDocument.Properties[LoanKey], 0));
        Assert.Equal("Alice", graph["borrower"]);
        Assert.Equal("2026-01-01", graph["since"]);
        Assert.Equal("keep", graph["legacyExtra"]);
        var protectedSecret = Assert.IsType<string>(graph["secret"]);
        Assert.NotEqual("top-secret", protectedSecret);
        Assert.StartsWith(CatalogPropertyProtection.EnvelopePrefix, protectedSecret, StringComparison.Ordinal);
        Assert.DoesNotContain("top-secret", protectedSecret, StringComparison.Ordinal);
        Assert.Empty(protectedDocument.Properties.MalformedTypedPropertyKeys);
        Assert.IsNotType<LoanModel>(protectedDocument.Properties[LoanKey]);

        var unlocked = CatalogPropertyProtection.ReadObjectFields(LoanKey, protectedDocument.Properties[LoanKey]);
        var unlockedGraph = Assert.IsType<Dictionary<string, object?>>(
            CatalogItemProjection.NormalizeStorageContainers(unlocked, 0));
        Assert.Equal("top-secret", unlockedGraph["secret"]);
        Assert.Equal("keep", unlockedGraph["legacyExtra"]);
    }

    [Fact]
    public void PluginProviderRegistersSeparateItemAndCatalogModelsForTheSameKey()
    {
        using var container = new Container();
        container.RegisterInstance(new PluginConfigurationStore(null!));
        PluginServiceRegistrator.RegisterServices(container,
            [Plugin(LoanKey, modelType: typeof(LoanModel), catalogModelType: typeof(CatalogSettingsModel))]);

        Assert.Equal(typeof(LoanModel), CatalogPropertyModelRegistry.Registrations[LoanKey]);
        Assert.Equal(typeof(CatalogSettingsModel), CatalogPropertyModelRegistry.CatalogRegistrations[LoanKey]);

        var itemDocument = RawDocument("entry", LoanKey, new Dictionary<string, object?>
        {
            ["borrower"] = "Alice"
        });
        Assert.Equal("Alice", Assert.IsType<LoanModel>(itemDocument.Properties[LoanKey]).Borrower);

        var catalogDocument = new CatalogPropertiesDocument
        {
            Properties = new PropertiesCollection(new Dictionary<string, object?>
            {
                [LoanKey] = new Dictionary<string, object?> { ["label"] = "Catalog label" }
            })
        };
        Assert.Equal("Catalog label",
            Assert.IsType<CatalogSettingsModel>(catalogDocument.Properties[LoanKey]).Label);
    }

    [Fact]
    public void CatalogPropertyModelsHydrateSerializeAndPreserveDisabledValues()
    {
        CatalogPropertyModelRegistry.SetPluginModels([], [new(LoanKey, typeof(LoanModel))]);
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repository = (CatalogPropertiesDocumentRepository)
            new RepositoryManager(manager).For<CatalogPropertiesDocument>();
        var rawLoan = RawLoan("Alice", "2026-01-01", "keep-me");
        var rawDocument = new CatalogPropertiesDocument().WithStorageProperties(
            new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [LoanKey] = rawLoan,
                ["plugin.unregistered"] = new Dictionary<string, object?> { ["value"] = 7L }
            }));
        repository.Save(CatalogPropertiesDocument.DocumentId, rawDocument);

        var loaded = repository.Get(CatalogPropertiesDocument.DocumentId)!;
        var loan = Assert.IsType<LoanModel>(loaded.Properties[LoanKey]);
        Assert.Equal("Alice", loan.Borrower);
        Assert.Equal("keep-me", loan.Secret);
        Assert.Empty(loaded.Properties.MalformedTypedPropertyKeys);
        Assert.True(loaded.Properties.TryGetOriginalStoredValue(LoanKey, out var importedBaseline));
        Assert.Equal("keep", Assert.IsType<Dictionary<string, object?>>(importedBaseline)["legacyExtra"]);
        Assert.Equal(7L, Assert.IsType<Dictionary<string, object?>>(loaded.Properties["plugin.unregistered"])["value"]);

        loan.Borrower = "Bob";
        loan.Since = "2026-02-02";
        loan.Secret = "new-secret";
        repository.Save(CatalogPropertiesDocument.DocumentId, loaded);

        using (var stored = repository.Collection.GetDocument(CatalogPropertiesDocument.DocumentId))
        {
            var properties = stored!.GetDictionary(nameof(CatalogPropertiesDocument.Properties))!;
            var graph = Assert.IsType<Dictionary<string, object?>>(
                CatalogItemProjection.NormalizeStorageContainers(properties.GetValue(LoanKey), 0));
            Assert.Equal("Bob", graph["borrower"]);
            Assert.Equal("2026-02-02", graph["since"]);
            Assert.Equal("new-secret", graph["secret"]);
            Assert.Equal("keep", graph["legacyExtra"]);
            Assert.Equal(7L, Assert.IsType<Dictionary<string, object?>>(
                CatalogItemProjection.NormalizeStorageContainers(properties.GetValue("plugin.unregistered"), 0))["value"]);
        }

        Assert.Equal("Bob", Assert.IsType<LoanModel>(repository.Get(CatalogPropertiesDocument.DocumentId)!
            .Properties[LoanKey]).Borrower);

        CatalogPropertyModelRegistry.SetPluginModels([], []);
        var disabled = repository.Get(CatalogPropertiesDocument.DocumentId)!;
        var preserved = Assert.IsType<Dictionary<string, object?>>(
            CatalogItemProjection.NormalizeStorageContainers(disabled.Properties[LoanKey], 0));
        Assert.Equal("Bob", preserved["borrower"]);
        Assert.Equal("keep", preserved["legacyExtra"]);
        Assert.Empty(disabled.Properties.MalformedTypedPropertyKeys);
    }

    [Fact]
    public async Task MalformedCatalogTypedPropertyIsReportedAsMetadataLossAndPreservedWhenConfirmed()
    {
        CatalogPropertyModelRegistry.SetPluginModels([], [new(BothFailKey, typeof(BothFailModel))]);
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("catalog.json", "previous");
        var catalogProperties = new CatalogPropertiesDocument
        {
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [BothFailKey] = "not-a-model",
                ["plugin.note"] = "kept"
            })
        };
        var properties = catalogProperties.Properties;
        Assert.Equal([BothFailKey], properties.MalformedTypedPropertyKeys);
        var formats = new FileFormatManager([new SaveJsonWriter()]);
        var saver = new CatalogSaveService(formats);

        Assert.False(await saver.SaveAsync(path, [], [], preview =>
        {
            var item = Assert.Single(preview.Items);
            Assert.Equal(CatalogPropertiesProjection.CatalogMetadataCategory, item.Category);
            Assert.Equal(FileFormatDataLossFields.PropertyKeyPrefix + BothFailKey, item.Name);
            Assert.Equal(1, item.AffectedCount);
            return Task.FromResult(false);
        }, selectedFormatId: FormatId, catalogProperties: properties));
        Assert.Equal("previous", await File.ReadAllTextAsync(path));

        Assert.True(await saver.SaveAsync(path, [], [], preview =>
        {
            Assert.Contains(preview.Items, item => item.Category == CatalogPropertiesProjection.CatalogMetadataCategory &&
                item.Name == FileFormatDataLossFields.PropertyKeyPrefix + BothFailKey);
            return Task.FromResult(true);
        }, selectedFormatId: FormatId, catalogProperties: properties));
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        var payload = json.RootElement.GetProperty("payload");
        Assert.Equal("not-a-model", payload.GetProperty(BothFailKey).GetString());
        Assert.Equal("kept", payload.GetProperty("plugin.note").GetString());
    }

    [Fact]
    public async Task CatalogPropertiesRoundTripThroughSaveLoadExportAndConversion()
    {
        CatalogPropertyModelRegistry.SetPluginModels([], [new(LoanKey, typeof(LoanModel))]);
        using var workspace = new TestWorkspace();
        var formats = new FileFormatManager([new AscdCatalogFixture(), new JsonWriterFixture()]);
        var saver = new CatalogSaveService(formats);
        var source = workspace.GetPath("source.ascd");
        var catalogProperties = new CatalogPropertiesDocument
        {
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [LoanKey] = RawLoan("Alice", "2026-01-01", "keep-me"),
                ["plugin.unregistered"] = new Dictionary<string, object?> { ["value"] = 9L }
            })
        };
        var loan = Assert.IsType<LoanModel>(catalogProperties.Properties[LoanKey]);
        loan.Borrower = "Bob";

        Assert.True(await saver.SaveAsync(source, [], [], confirmLoss: null, selectedFormatId: "advanced-skycd",
            catalogProperties: catalogProperties.Properties));

        var imported = await LoadCatalogPropertiesAsync(formats, source, workspace, "loaded");
        var importedLoan = Assert.IsType<LoanModel>(imported[LoanKey]);
        Assert.Equal("Bob", importedLoan.Borrower);
        Assert.Equal("2026-01-01", importedLoan.Since);
        Assert.True(imported.TryGetOriginalStoredValue(LoanKey, out var importedBaseline));
        Assert.Equal("keep", Assert.IsType<Dictionary<string, object?>>(importedBaseline)["legacyExtra"]);
        Assert.Equal(9L, Assert.IsType<Dictionary<string, object?>>(
            CatalogItemProjection.NormalizeStorageContainers(imported["plugin.unregistered"], 0))["value"]);

        var export = workspace.GetPath("export.json");
        await saver.ExportAsync(export, FormatId, [], [], catalogProperties: imported);
        using (var json = JsonDocument.Parse(await File.ReadAllTextAsync(export)))
        {
            var payload = json.RootElement.GetProperty("payload");
            var exportedLoan = payload.GetProperty(LoanKey);
            Assert.Equal("Bob", exportedLoan.GetProperty("borrower").GetString());
            Assert.Equal("keep", exportedLoan.GetProperty("legacyExtra").GetString());
            Assert.Equal(9L, payload.GetProperty("plugin.unregistered").GetProperty("value").GetInt64());
        }

        var destination = workspace.GetPath("converted.ascd");
        var result = await new CatalogConversion(formats).ConvertAsync(source, destination,
            "advanced-skycd", "advanced-skycd", overwrite: false, CancellationToken.None);
        Assert.Equal("advanced-skycd", result.OutputFormatId);
        var converted = await LoadCatalogPropertiesAsync(formats, destination, workspace, "converted");
        var convertedLoan = Assert.IsType<LoanModel>(converted[LoanKey]);
        Assert.Equal("Bob", convertedLoan.Borrower);
        Assert.True(converted.TryGetOriginalStoredValue(LoanKey, out var convertedBaseline));
        Assert.Equal("keep", Assert.IsType<Dictionary<string, object?>>(convertedBaseline)["legacyExtra"]);
        Assert.Equal(9L, Assert.IsType<Dictionary<string, object?>>(
            CatalogItemProjection.NormalizeStorageContainers(converted["plugin.unregistered"], 0))["value"]);
    }

    [Fact]
    public async Task UnregisteredCollectionsSurviveNativeRoundTrip()
    {
        using var workspace = new TestWorkspace();
        var formats = new FileFormatManager([new AscdCatalogFixture()]);
        var path = workspace.GetPath("collections.ascd");
        var graph = new Dictionary<string, object?>
        {
            ["collections"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["id"] = "static", ["name"] = "Favorites", ["entryIds"] = new List<string> { "entry" }
                }
            }
        };
        var dynamicGraph = new Dictionary<string, object?>
        {
            ["collections"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["id"] = "dynamic", ["name"] = "Saved search", ["savedQueryJson"] = "{\"version\":2}"
                }
            }
        };
        var properties = new PropertiesCollection { ["skycd.virtual_collections"] = graph, ["skycd.dynamic_collections"] = dynamicGraph };
        Assert.True(await new CatalogSaveService(formats).SaveAsync(path, [], [], confirmLoss: null,
            selectedFormatId: "advanced-skycd", catalogProperties: properties));
        var restored = await LoadCatalogPropertiesAsync(formats, path, workspace, "collections-restored");
        Assert.Equal(JsonSerializer.Serialize(graph), JsonSerializer.Serialize(
            CatalogItemProjection.NormalizeStorageContainers(restored["skycd.virtual_collections"], 0)));
        Assert.Equal(JsonSerializer.Serialize(dynamicGraph), JsonSerializer.Serialize(
            CatalogItemProjection.NormalizeStorageContainers(restored["skycd.dynamic_collections"], 0)));
    }

    [Fact]
    public async Task WriterAssessmentControlsCatalogPropertyLoss()
    {
        using var workspace = new TestWorkspace();
        var properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["plugin.note"] = "kept"
        });

        var plain = new PlainMetadataWriter();
        var plainPath = workspace.CreateFile("plain.meta", "previous");
        var plainSaved = await new CatalogSaveService(new FileFormatManager([plain])).SaveAsync(plainPath, [], [], preview =>
        {
            var item = Assert.Single(preview.Items);
            Assert.Equal(CatalogPropertiesProjection.CatalogMetadataCategory, item.Category);
            Assert.Equal("plugin.note", item.Name);
            return Task.FromResult(false);
        }, selectedFormatId: plain.SupportedFormat.FormatId, catalogProperties: properties);
        Assert.False(plainSaved);
        Assert.Equal("previous", await File.ReadAllTextAsync(plainPath));
        Assert.Null(plain.WrittenMetadata);

        Assert.True(await new CatalogSaveService(new FileFormatManager([plain])).SaveAsync(plainPath, [], [], preview =>
        {
            Assert.Contains(preview.Items, item => item.Category == CatalogPropertiesProjection.CatalogMetadataCategory &&
                item.Name == "plugin.note");
            return Task.FromResult(true);
        }, selectedFormatId: plain.SupportedFormat.FormatId, catalogProperties: properties));
        Assert.Equal("kept", plain.WrittenMetadata!["plugin.note"]);

        var preserving = new PreservingMetadataWriter();
        var preservingPath = workspace.GetPath("preserving.meta");
        var preservingSaved = await new CatalogSaveService(new FileFormatManager([preserving])).SaveAsync(preservingPath, [], [],
            preview => throw new InvalidOperationException("A writer that preserves metadata should not prompt."),
            selectedFormatId: preserving.SupportedFormat.FormatId, catalogProperties: properties);
        Assert.True(preservingSaved);
        Assert.Equal("kept", preserving.WrittenMetadata!["plugin.note"]);
    }

    [Fact]
    public async Task IndependentAndTemporaryCatalogsPersistCatalogPropertiesAndPreserveHostValues()
    {
        CatalogPropertyModelRegistry.SetPluginModels([], [new(LoanKey, typeof(LoanModel))]);
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var entries = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        entries.Save("entry", new CatalogDocument { Id = "entry", Name = "Entry" });
        var propertiesRepository = (CatalogPropertiesDocumentRepository)repositories.For<CatalogPropertiesDocument>();
        propertiesRepository.Replace(new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [LoanKey] = RawLoan("Alice", "2026-01-01", "keep-me"),
            ["plugin.unregistered"] = new Dictionary<string, object?> { ["value"] = 5L },
            [InternetSourceRefreshSettings.EncryptedConnectionKey] = "host-value"
        }));
        var state = new OpenCatalogState();
        state.Attach(entries);
        using var catalogHost = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: databaseManager);
        var service = catalogHost.ForPlugin("catalog-properties-test");
        using var displayed = service.Active;
        Assert.IsType<LoanModel>(displayed.Properties[LoanKey]);

        using (var independent = service["5241545"])
        {
            ((CatalogPropertiesDocumentRepository)((IndependentCatalog)independent)
                .Repositories.For<CatalogPropertiesDocument>()).Replace(new PropertiesCollection(
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    [LoanKey] = RawLoan("Alice", "2026-01-01", "keep-me"),
                    ["plugin.unregistered"] = new Dictionary<string, object?> { ["value"] = 5L },
                    [InternetSourceRefreshSettings.EncryptedConnectionKey] = "host-value"
                }));
            var properties = independent.Properties;
            properties[LoanKey] = new LoanModel { Borrower = "Bob", Since = "2026-02-02" };
            properties["plugin.note"] = "new";
            await independent.SaveAsync();
            var hydrated = Assert.IsType<LoanModel>(independent.Properties[LoanKey]);
            Assert.Equal("Bob", hydrated.Borrower);
            Assert.Equal("new", independent.Properties["plugin.note"]);
            Assert.Equal("host-value",
                ((IndependentCatalog)independent).Repositories.For<CatalogPropertiesDocument>()
                    .Get(CatalogPropertiesDocument.DocumentId)!.Properties[InternetSourceRefreshSettings.EncryptedConnectionKey]);
            var raw = ((IndependentCatalog)independent).Repositories.For<CatalogPropertiesDocument>()
                .Get(CatalogPropertiesDocument.DocumentId)!.Properties;
            Assert.True(raw.TryGetOriginalStoredValue(LoanKey, out var baseline));
            Assert.Equal("keep", Assert.IsType<Dictionary<string, object?>>(baseline)["legacyExtra"]);
            Assert.Equal(5L, Assert.IsType<Dictionary<string, object?>>(
                CatalogItemProjection.NormalizeStorageContainers(raw["plugin.unregistered"], 0))["value"]);
        }

        using var temporary = service.CreateTemporary();
        await temporary.Items.ReplaceAsync(displayed.Items.GetAll());
        Assert.Equal("Alice", Assert.IsType<LoanModel>(temporary.Properties[LoanKey]).Borrower);
        var temporaryProperties = temporary.Properties;
        temporaryProperties[LoanKey] = new LoanModel { Borrower = "Temporary", Since = "2026-03-03" };
        temporaryProperties["plugin.note"] = "temporary";
        await temporary.SaveAsync();
        Assert.Equal("Temporary", Assert.IsType<LoanModel>(temporary.Properties[LoanKey]).Borrower);
        Assert.Equal("temporary", temporary.Properties["plugin.note"]);
    }

    [Fact]
    public async Task DisplayedCatalogPersistsCatalogPropertiesAndPreservesHostValues()
    {
        CatalogPropertyModelRegistry.SetPluginModels([], [new(LoanKey, typeof(LoanModel))]);
        using var workspace = new TestWorkspace();
        using var databaseManager = new DatabaseManager();
        databaseManager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(databaseManager);
        var entries = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        entries.Save("entry", new CatalogDocument { Id = "entry", Name = "Entry" });
        var propertiesRepository = (CatalogPropertiesDocumentRepository)repositories.For<CatalogPropertiesDocument>();
        propertiesRepository.Replace(new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [LoanKey] = RawLoan("Alice", "2026-01-01", "keep-me"),
            ["plugin.unregistered"] = new Dictionary<string, object?> { ["value"] = 5L },
            [InternetSourceRefreshSettings.EncryptedConnectionKey] = "host-value"
        }));
        var state = new OpenCatalogState();
        state.Attach(entries);
        using var catalogHost = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: databaseManager);
        var service = catalogHost.ForPlugin("catalog-properties-displayed-test");
        using var displayed = service.Active;

        var displayedProperties = displayed.Properties;
        displayedProperties[LoanKey] = new LoanModel { Borrower = "Bob", Since = "2026-02-02" };
        displayedProperties["plugin.note"] = "new";
        displayedProperties[InternetSourceRefreshSettings.EncryptedConnectionKey] = "plugin-value";
        await displayed.SaveAsync();

        var stored = propertiesRepository.ReadProperties();
        var loan = Assert.IsType<LoanModel>(stored[LoanKey]);
        Assert.Equal("Bob", loan.Borrower);
        Assert.Equal("new", stored["plugin.note"]);
        Assert.Equal("host-value", stored[InternetSourceRefreshSettings.EncryptedConnectionKey]);
        Assert.Equal(5L, Assert.IsType<Dictionary<string, object?>>(
            CatalogItemProjection.NormalizeStorageContainers(stored["plugin.unregistered"], 0))["value"]);
        Assert.True(stored.TryGetOriginalStoredValue(LoanKey, out var baseline));
        Assert.Equal("keep", Assert.IsType<Dictionary<string, object?>>(baseline)["legacyExtra"]);
        Assert.Equal("Bob", Assert.IsType<LoanModel>(displayed.Properties[LoanKey]).Borrower);
        Assert.True(displayed.HasUnsavedChanges);
        Assert.True(state.HasUnsavedChanges);
    }

    [Fact]
    public void CatalogArrayModelRoundTripsAndPreservesUnknownElementFields()
    {
        const string definitionsKey = "plugin.definitions";
        CatalogPropertyModelRegistry.SetPluginModels([], [new(definitionsKey, typeof(CatalogDefinitionList))]);
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repository = (CatalogPropertiesDocumentRepository)
            new RepositoryManager(manager).For<CatalogPropertiesDocument>();
        repository.Replace(new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [definitionsKey] = new List<object?>
            {
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["id"] = "archive", ["name"] = "Archive", ["legacyExtra"] = "keep-me"
                }
            }
        }));

        var loaded = repository.Get(CatalogPropertiesDocument.DocumentId)!;
        var definitions = Assert.IsType<CatalogDefinitionList>(loaded.Properties[definitionsKey]);
        var definition = Assert.Single(definitions);
        Assert.Equal("archive", definition.Id);
        Assert.Equal("Archive", definition.Name);
        Assert.True(loaded.Properties.TryGetOriginalStoredValue(definitionsKey, out var baseline));
        var baselineItem = Assert.IsType<Dictionary<string, object?>>(
            Assert.IsType<List<object?>>(baseline)[0]);
        Assert.Equal("keep-me", baselineItem["legacyExtra"]);

        definition.Name = "Archive 2";
        repository.Save(CatalogPropertiesDocument.DocumentId, loaded);

        using (var stored = repository.Collection.GetDocument(CatalogPropertiesDocument.DocumentId))
        {
            var properties = stored!.GetDictionary(nameof(CatalogPropertiesDocument.Properties))!;
            var graph = Assert.IsType<List<object?>>(
                CatalogItemProjection.NormalizeStorageContainers(properties.GetValue(definitionsKey), 0));
            var item = Assert.IsType<Dictionary<string, object?>>(graph[0]);
            Assert.Equal("archive", item["id"]);
            Assert.Equal("Archive 2", item["name"]);
            Assert.Equal("keep-me", item["legacyExtra"]);
        }

        CatalogPropertyModelRegistry.SetPluginModels([], []);
        var disabled = repository.Get(CatalogPropertiesDocument.DocumentId)!;
        var preserved = Assert.IsType<List<object?>>(
            CatalogItemProjection.NormalizeStorageContainers(disabled.Properties[definitionsKey], 0));
        var preservedItem = Assert.IsType<Dictionary<string, object?>>(preserved[0]);
        Assert.Equal("Archive 2", preservedItem["name"]);
        Assert.Equal("keep-me", preservedItem["legacyExtra"]);
    }

    private static async Task<PropertiesCollection> LoadCatalogPropertiesAsync(FileFormatManager formats,
        string path, TestWorkspace workspace, string databaseName)
    {
        using var databaseManager = new DatabaseManager();
        using var connection = databaseManager.Connect("default", workspace.GetPath(databaseName));
        var repositories = new RepositoryManager(databaseManager);
        await new CatalogLoadService(formats).LoadWithFormatAsync(path,
            (payload, formatId, _) =>
            {
                CatalogImport.ReplaceContents(repositories, payload, formatId, () => { });
                return 0;
            }, new Progress<int>());
        return ((CatalogPropertiesDocumentRepository)repositories.For<CatalogPropertiesDocument>())
            .ReadProperties();
    }

    private static CatalogDocument RawDocument(string id, string propertyName, object? value) => new()
    {
        Id = id,
        Name = id,
        Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [propertyName] = value
        })
    };

    private static Dictionary<string, object?> RawLoan(string borrower, string since, string secret) => new(StringComparer.Ordinal)
    {
        ["borrower"] = borrower,
        ["since"] = since,
        ["secret"] = secret,
        ["legacyExtra"] = "keep"
    };

    private static CatalogDocument MalformedDocument(string id, string name,
        IDictionary<string, object?> properties) => new()
        {
            Id = id,
            Name = name,
            Properties = new PropertiesCollection(new Dictionary<string, object?>(properties, StringComparer.Ordinal))
        };

    private static DiscoveredPlugin Plugin(string propertyName, string id = "fixture.loans",
        Type? modelType = null, Type? catalogModelType = null) => new()
        {
            Id = id,
            Name = id,
            Version = new Version(1, 0, 0),
            MinHostVersion = new Version(3, 0, 0),
            FileName = id + ".dll",
            Capabilities = [new LoanPropertyProvider(propertyName, modelType, catalogModelType)]
        };

    public sealed class TestLiveSourceConfiguration : ILiveSourceConfigurationModel
    {
        public bool IsEnabled { get; set; } = true;
        public string Filter { get; set; } = string.Empty;
    }

    public sealed class LoanModel
    {
        public string Borrower { get; set; } = string.Empty;
        public string Since { get; set; } = string.Empty;
        public string Secret { get; set; } = string.Empty;
    }

    public sealed class CatalogSettingsModel
    {
        public string Label { get; set; } = string.Empty;
    }

    public sealed class CatalogDefinition
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;
    }

    [JsonConverter(typeof(CatalogDefinitionListConverter))]
    public sealed class CatalogDefinitionList : List<CatalogDefinition>
    {
        public CatalogDefinitionList()
        {
        }

        public CatalogDefinitionList(IEnumerable<CatalogDefinition> definitions) : base(definitions)
        {
        }

        public static bool TryParse(object? stored, out CatalogDefinitionList model)
        {
            model = new CatalogDefinitionList();
            if (stored is string or null || stored is not System.Collections.IEnumerable items)
            {
                return false;
            }

            foreach (var item in items)
            {
                if (item is not IReadOnlyDictionary<string, object?> fields ||
                    !fields.TryGetValue("id", out var rawId) || rawId is not string id ||
                    string.IsNullOrWhiteSpace(id) ||
                    !fields.TryGetValue("name", out var rawName) || rawName is not string name ||
                    string.IsNullOrWhiteSpace(name))
                {
                    return false;
                }

                model.Add(new CatalogDefinition { Id = id, Name = name });
            }

            return true;
        }
    }

    public sealed class CatalogDefinitionListConverter : JsonConverter<CatalogDefinitionList>
    {
        public override CatalogDefinitionList Read(ref Utf8JsonReader reader, Type typeToConvert,
            JsonSerializerOptions options)
        {
            var items = JsonSerializer.Deserialize<List<CatalogDefinition>>(ref reader, options);
            if (items is null)
            {
                throw new JsonException("Expected a definition array.");
            }

            return new CatalogDefinitionList(items);
        }

        public override void Write(Utf8JsonWriter writer, CatalogDefinitionList value,
            JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var definition in value)
            {
                JsonSerializer.Serialize(writer, definition, options);
            }

            writer.WriteEndArray();
        }
    }

    public sealed class HookModel
    {
        private static int calls;
        private static object? lastStored;

        public string Value { get; set; } = string.Empty;

        public static int Calls => calls;
        public static object? LastStored => lastStored;

        public static void Reset()
        {
            calls = 0;
            lastStored = null;
        }

        public static bool TryParse(object? stored, out HookModel model)
        {
            calls++;
            lastStored = stored;
            if (stored is IReadOnlyDictionary<string, object?> throwingFields &&
                throwingFields.TryGetValue("throwHook", out var flag) &&
                flag is true)
            {
                throw new InvalidOperationException("hook failed");
            }

            if (stored is IReadOnlyDictionary<string, object?> fields &&
                fields.TryGetValue("value", out var raw) &&
                raw is string text &&
                text.StartsWith("hook:", StringComparison.Ordinal))
            {
                model = new HookModel { Value = text[5..].ToUpperInvariant() };
                return true;
            }

            model = new HookModel();
            return false;
        }
    }

    public sealed class NullOutHookModel
    {
        private static int calls;

        public string Value { get; set; } = string.Empty;

        public static int Calls => calls;

        public static void Reset() => calls = 0;

        public static bool TryParse(object? stored, out NullOutHookModel model)
        {
            calls++;
            model = null!;
            return true;
        }
    }

    public sealed class BothFailModel
    {
        public string Value { get; set; } = "defaults";

        public static bool TryParse(object? stored, out BothFailModel model)
        {
            model = new BothFailModel();
            return false;
        }
    }

    public sealed class ThrowingGetterModel
    {
        private string? value;

        public string Value
        {
            get => throw new InvalidOperationException("write failed");
            set => this.value = value;
        }

        public static bool TryParse(object? stored, out ThrowingGetterModel model)
        {
            model = new ThrowingGetterModel();
            if (stored is IReadOnlyDictionary<string, object?> fields &&
                fields.TryGetValue("value", out var raw) &&
                raw is string text)
            {
                model.value = text;
                return true;
            }

            return false;
        }
    }

    private sealed class LoanPropertyProvider(string propertyName, Type? modelType = null,
        Type? catalogModelType = null) : ICatalogPropertyModelProvider
    {
        public IDictionary<string, Type> ItemPropertyModels { get; } =
            new Dictionary<string, Type> { [propertyName] = modelType ?? typeof(LoanModel) };

        public IDictionary<string, Type> CatalogPropertyModels { get; } = catalogModelType is null
            ? new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
            {
                [propertyName] = catalogModelType
            };
    }

    private sealed class SecretProvider(string name) : IHasSecretProperties
    {
        public string[] SecretPropertiesNames => [name];
    }

    private class PlainMetadataWriter : IFileWriter
    {
        public virtual FileFormatDescriptor SupportedFormat => new("plain-metadata", "Plain metadata", [".meta"], [], false, true);
        public Dictionary<string, object?>? WrittenMetadata { get; private set; }

        public virtual Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
            ICatalog catalog, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FileFormatDataLossItem>>(
                catalog.Properties.Select(pair => new FileFormatDataLossItem(
                    FileFormatDataLossCategories.CatalogMetadata, pair.Key, 1)).ToArray());

        public Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken)
        {
            WrittenMetadata = catalog.Properties.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            return WriteMarkerAsync(destinationPath, cancellationToken);
        }

        private static async Task<long> WriteMarkerAsync(string destinationPath,
            CancellationToken cancellationToken)
        {
            var bytes = "written"u8.ToArray();
            await File.WriteAllBytesAsync(destinationPath, bytes, cancellationToken);
            return bytes.Length;
        }
    }

    private sealed class PreservingMetadataWriter : PlainMetadataWriter
    {
        public override FileFormatDescriptor SupportedFormat =>
            new("preserving-metadata", "Preserving metadata", [".meta"], [], false, true);

        public override Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
            ICatalog catalog, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FileFormatDataLossItem>>([]);
    }

    private sealed class SaveJsonWriter : IFileWriter
    {
        private readonly JsonWriterFixture writer = new();

        public FileFormatDescriptor SupportedFormat => writer.SupportedFormat with { CanRead = true };

        public Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
            ICatalog catalog, CancellationToken cancellationToken = default) =>
            writer.AssessDataLossAsync(fileName, catalog, cancellationToken);

        public Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken) =>
            writer.WriteAsync(destinationPath, catalog, cancellationToken);
    }
}

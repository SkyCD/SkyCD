using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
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
        CatalogPropertyModelRegistry.SetPluginModels([]);
        HookModel.Reset();
        NullOutHookModel.Reset();
    }

    public void Dispose()
    {
        CatalogPropertyModelRegistry.SetPluginModels([]);
        CatalogPropertyProtection.CatalogPassword = null;
        CatalogPropertyProtection.DefaultPassword = null;
        CatalogPropertyProtection.NextSavePassword = null;
    }

    [Fact]
    public void BuiltInItemLocationHydratesAndKeepsUnknownFieldsAcrossRepositoryRoundTrip()
    {
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repository = (CatalogDocumentRepository)new RepositoryManager(manager).For<CatalogDocument>();
        var rawLocation = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["sourceId"] = "loc-1",
            ["name"] = "Shelf",
            ["address"] = "Street 1",
            ["legacyExtra"] = new Dictionary<string, object?>
            {
                ["tier"] = 2L,
                ["flags"] = new List<object?> { "a", 3L }
            }
        };
        var document = new CatalogDocument
        {
            Id = "entry",
            Name = "Entry",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [KnownPropertyKeys.ItemLocation] = rawLocation
            })
        };

        var location = Assert.IsType<ItemLocation>(document.Properties[KnownPropertyKeys.ItemLocation]);
        Assert.Equal("loc-1", location.SourceId);
        Assert.Equal("Shelf", location.Name);
        Assert.Equal("Street 1", location.Address);
        Assert.Empty(document.Properties.MalformedTypedPropertyKeys);
        Assert.True(document.Properties.TryGetOriginalStoredValue(KnownPropertyKeys.ItemLocation, out var original));
        Assert.True(Assert.IsType<Dictionary<string, object?>>(original).ContainsKey("legacyExtra"));

        document.Properties[KnownPropertyKeys.ItemLocation] = new ItemLocation
        {
            SourceId = "loc-2",
            Name = "New shelf",
            City = "Vilnius"
        };
        repository.Save(document.Id, document);

        using (var stored = repository.Collection.GetDocument(document.Id))
        {
            var properties = stored!.GetDictionary(nameof(CatalogDocument.Properties))!;
            var graph = Assert.IsType<Dictionary<string, object?>>(
                CatalogRecordProjection.NormalizeStorageContainers(
                    properties.GetValue(KnownPropertyKeys.ItemLocation), 0));
            Assert.Equal("loc-2", graph["sourceId"]);
            Assert.Equal("New shelf", graph["name"]);
            Assert.Equal("Vilnius", graph["city"]);
            var extra = Assert.IsType<Dictionary<string, object?>>(graph["legacyExtra"]);
            Assert.Equal(2L, extra["tier"]);
            Assert.Equal(new object?[] { "a", 3L }, Assert.IsAssignableFrom<IEnumerable<object?>>(extra["flags"]));
        }

        repository.InvalidateSnapshot();
        var reopened = repository.Get(document.Id)!;
        var hydrated = Assert.IsType<ItemLocation>(reopened.Properties[KnownPropertyKeys.ItemLocation]);
        Assert.Equal("loc-2", hydrated.SourceId);
        Assert.True(reopened.Properties.TryGetOriginalStoredValue(KnownPropertyKeys.ItemLocation, out var baseline));
        Assert.True(Assert.IsType<Dictionary<string, object?>>(baseline).ContainsKey("legacyExtra"));
    }

    [Fact]
    public void LiveSourceConfigurationIsFirstBuiltInRegistrationAndPreservesRawDictionaries()
    {
        var registrations = CatalogPropertyModelRegistry.Registrations;
        Assert.Equal(KnownPropertyKeys.LiveSourceConfiguration, registrations.Keys.First());
        Assert.Equal(typeof(ILiveSourceConfigurationModel),
            registrations[KnownPropertyKeys.LiveSourceConfiguration]);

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
                CatalogRecordProjection.NormalizeStorageContainers(preserved.Properties[LoanKey], 0));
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
        CatalogPropertyModelRegistry.SetPluginModels(
        [
            new(LoanKey, typeof(LoanModel)),
            new(KnownPropertyKeys.ItemLocation, typeof(ItemLocation))
        ]);
        var rawLoan = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["Borrower"] = "Alice",
            ["Since"] = "2026-01-01",
            ["legacyExtra"] = new Dictionary<string, object?> { ["tier"] = 2L },
            ["skycd.unknown"] = true
        };
        var rawLocation = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["sourceId"] = "loc-1",
            ["name"] = "Shelf",
            ["legacyExtra"] = "keep-location"
        };
        var document = new CatalogDocument
        {
            Id = "entry",
            Name = "Entry",
            Properties = new PropertiesCollection(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [LoanKey] = rawLoan,
                [KnownPropertyKeys.ItemLocation] = rawLocation
            })
        };
        var loan = Assert.IsType<LoanModel>(document.Properties[LoanKey]);
        Assert.Equal("Alice", loan.Borrower);
        loan.Borrower = "Bob";
        loan.Since = "2026-02-02";
        var location = Assert.IsType<ItemLocation>(document.Properties[KnownPropertyKeys.ItemLocation]);
        location = location with { Name = "Renamed shelf" };
        document.Properties[KnownPropertyKeys.ItemLocation] = location;

        var serialized = CatalogPropertyModelRegistry.SerializeCollectionForStorage(document.Properties);
        var loanGraph = Assert.IsType<Dictionary<string, object?>>(
            CatalogRecordProjection.NormalizeStorageContainers(serialized[LoanKey], 0));
        Assert.Equal("Bob", loanGraph["borrower"]);
        Assert.Equal("2026-02-02", loanGraph["since"]);
        Assert.DoesNotContain("Borrower", loanGraph.Keys);
        Assert.Equal(true, loanGraph["skycd.unknown"]);
        Assert.Equal(2L, Assert.IsType<Dictionary<string, object?>>(loanGraph["legacyExtra"])["tier"]);
        var locationGraph = Assert.IsType<Dictionary<string, object?>>(
            CatalogRecordProjection.NormalizeStorageContainers(serialized[KnownPropertyKeys.ItemLocation], 0));
        Assert.Equal("loc-1", locationGraph["sourceId"]);
        Assert.Equal("Renamed shelf", locationGraph["name"]);
        Assert.Equal("keep-location", locationGraph["legacyExtra"]);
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
        CatalogPropertyModelRegistry.SetPluginModels([new(BothFailKey, typeof(BothFailModel))]);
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
                  "skycd.item_location": {
                    "sourceId": "loc-1",
                    "name": "Shelf",
                    "legacyExtra": "keep-location"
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
        var location = Assert.IsType<ItemLocation>(saved.Properties[KnownPropertyKeys.ItemLocation]);
        Assert.False(string.IsNullOrWhiteSpace(location.SourceId));
        Assert.Equal("Shelf", location.Name);
        Assert.True(saved.Properties.TryGetOriginalStoredValue(KnownPropertyKeys.ItemLocation, out var locationBaseline));
        Assert.Equal("keep-location",
            Assert.IsType<Dictionary<string, object?>>(locationBaseline)["legacyExtra"]);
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
        entry.Properties[KnownPropertyKeys.ItemLocation] = new Dictionary<string, object?>
        {
            ["sourceId"] = "loc-1",
            ["name"] = "Shelf",
            ["legacyExtra"] = "keep-location"
        };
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

        using var active = service.GetCatalogRepository();
        var losses = await writer.AssessDataLossAsync("part.json", active);
        var malformedLoss = Assert.Single(losses, item => item.Name == "property:" + BothFailKey);
        Assert.Equal(1, malformedLoss.AffectedCount);
        Assert.Equal("Bad", malformedLoss.Sample);
        var activeExport = workspace.GetPath("active.json");
        await writer.WriteAsync(activeExport, active);
        AssertTypedJson(activeExport);

        using var part = service.CreateTemporaryCatalogRepository();
        await part.ReplaceDocumentsAsync(active.ReadDocumentsAsync());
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
            var location = properties.GetProperty(KnownPropertyKeys.ItemLocation);
            Assert.Equal(JsonValueKind.Object, location.ValueKind);
            Assert.Equal("loc-1", location.GetProperty("sourceId").GetString());
            Assert.Equal("keep-location", location.GetProperty("legacyExtra").GetString());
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
            [new CatalogRecord("entry", "Entry", CatalogRecordKind.File)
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
            CatalogRecordProjection.NormalizeStorageContainers(protectedDocument.Properties[LoanKey], 0));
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
            CatalogRecordProjection.NormalizeStorageContainers(unlocked, 0));
        Assert.Equal("top-secret", unlockedGraph["secret"]);
        Assert.Equal("keep", unlockedGraph["legacyExtra"]);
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
        Type? modelType = null) => new()
        {
            Id = id,
            Name = id,
            Version = new Version(1, 0, 0),
            MinHostVersion = new Version(3, 0, 0),
            FileName = id + ".dll",
            Capabilities = [new LoanPropertyProvider(propertyName, modelType)]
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

    private sealed class LoanPropertyProvider(string propertyName, Type? modelType = null)
        : ICatalogPropertyModelProvider
    {
        public IDictionary<string, Type> PropertyModels { get; } =
            new Dictionary<string, Type> { [propertyName] = modelType ?? typeof(LoanModel) };
    }

    private sealed class SecretProvider(string name) : IHasSecretProperties
    {
        public string[] SecretPropertiesNames => [name];
    }

    private sealed class SaveJsonWriter : IFileWriter
    {
        private readonly JsonWriterFixture writer = new();

        public FileFormatDescriptor SupportedFormat => writer.SupportedFormat with { CanRead = true };

        public Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
            ICatalogReadRepository catalog, CancellationToken cancellationToken) =>
            writer.AssessDataLossAsync(fileName, catalog, cancellationToken);

        public Task<long> WriteAsync(string destinationPath, ICatalogReadRepository catalog,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken cancellationToken) =>
            writer.WriteAsync(destinationPath, catalog, metadata, cancellationToken);
    }
}

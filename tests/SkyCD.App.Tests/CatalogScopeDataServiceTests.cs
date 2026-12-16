using System.Collections.Generic;
using System.Linq;
using SkyCD.Core.Catalog;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Issue #3137: the catalog-scope preflight (including the
/// <c>ICatalogAuxiliaryDataProvider</c> path) had no tests.
/// </summary>
public sealed class CatalogScopeDataServiceTests
{
    [Fact]
    public void Collect_EmptyCatalog_ReturnsNoItems()
    {
        var items = CatalogScopeDataService.Collect([], [], [], [], []);

        Assert.Empty(items);
    }

    [Fact]
    public void Collect_ReportsCollectionsTagsAndLocationsWithSamples()
    {
        var items = CatalogScopeDataService.Collect(
            [Collection("c1", "Alpha"), Collection("c2", "Beta"), Collection("c3", "Gamma"), Collection("c4", "Delta")],
            Defaults(),
            [new TagDocument { Id = "t1", Name = "Favorite" }],
            [new LocationDocument { Id = "l1", Name = "Shelf" }],
            []);

        Assert.Equal(3, items.Count);
        var collections = Assert.Single(items, item => item.Name == "virtualCollections");
        Assert.Equal(4, collections.AffectedCount);
        Assert.Equal("Alpha, Beta, Gamma", collections.Sample);
        Assert.Contains(items, item => item.Category == "tags" && item.Name == "tagDefinitions");
        Assert.Contains(items, item => item.Category == "locations" && item.Name == "locationDefinitions");
    }

    [Fact]
    public void Collect_ExcludesDefaultStatusesButKeepsCustomOnes()
    {
        var withDefaults = CatalogScopeDataService.Collect([], Defaults(), [], [], []);

        Assert.DoesNotContain(withDefaults, item => item.Name == "statusDefinitions");

        var custom = Defaults().Concat([new StatusVariantDocument { Id = "custom-x", Name = "Custom" }]).ToList();
        var withCustom = CatalogScopeDataService.Collect([], custom, [], [], []);

        var statuses = Assert.Single(withCustom, item => item.Name == "statusDefinitions");
        Assert.Equal(1, statuses.AffectedCount);
        Assert.Equal("Custom", statuses.Sample);
    }

    [Fact]
    public void Collect_MergesAuxiliaryGroupsSkipsFailuresAndZeroCounts()
    {
        var items = CatalogScopeDataService.Collect(
            [],
            Defaults(),
            [],
            [],
            [
                new GroupProvider([new CatalogAuxiliaryDataGroup("loans", "borrowers", 2, "Alice")]),
                new GroupProvider([]),
                new ThrowingProvider(),
            ]);

        var loans = Assert.Single(items);
        Assert.Equal("loans", loans.Category);
        Assert.Equal(2, loans.AffectedCount);
    }

    private static VirtualCollectionDocument Collection(string id, string name) =>
        new() { Id = id, Name = name };

    private static List<StatusVariantDocument> Defaults() =>
        new StatusVariantDocumentRepository().CreateDefaultEntries().ToList();

    private sealed class GroupProvider(IReadOnlyList<CatalogAuxiliaryDataGroup> groups) : ICatalogAuxiliaryDataProvider
    {
        public IReadOnlyList<CatalogAuxiliaryDataGroup> GetAuxiliaryData() => groups;
    }

    private sealed class ThrowingProvider : ICatalogAuxiliaryDataProvider
    {
        public IReadOnlyList<CatalogAuxiliaryDataGroup> GetAuxiliaryData() =>
            throw new System.InvalidOperationException("Auxiliary source unavailable.");
    }
}

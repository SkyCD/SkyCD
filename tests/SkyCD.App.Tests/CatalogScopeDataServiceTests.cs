using System.Collections.Generic;
using System.Linq;
using SkyCD.Core.Catalog;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Issue #3137: the catalog-scope preflight had no tests.
/// </summary>
public sealed class CatalogScopeDataServiceTests
{
    [Fact]
    public void Collect_EmptyCatalog_ReturnsNoItems()
    {
        var items = CatalogScopeDataService.Collect([]);

        Assert.Empty(items);
    }

    [Fact]
    public void Collect_ExcludesDefaultStatusesButKeepsCustomOnes()
    {
        var withDefaults = CatalogScopeDataService.Collect(Defaults());

        Assert.DoesNotContain(withDefaults, item => item.Name == "statusDefinitions");

        var custom = Defaults().Concat([new StatusVariantDocument { Id = "custom-x", Name = "Custom" }]).ToList();
        var withCustom = CatalogScopeDataService.Collect(custom);

        var statuses = Assert.Single(withCustom, item => item.Name == "statusDefinitions");
        Assert.Equal(1, statuses.AffectedCount);
        Assert.Equal("Custom", statuses.Sample);
    }

    private static List<StatusVariantDocument> Defaults() =>
        new StatusVariantDocumentRepository().CreateDefaultEntries().ToList();
}

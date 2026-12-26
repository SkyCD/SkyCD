using System.Collections.Generic;
using System.Linq;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Scope;
using SkyCD.SDK.FileFormats.DataLoss;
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

        Assert.False(items.HasLoss);
    }

    [Fact]
    public void Collect_ExcludesDefaultStatusesButKeepsCustomOnes()
    {
        var withDefaults = CatalogScopeDataService.Collect(Defaults());

        Assert.False(withDefaults.HasLoss);

        var custom = Defaults().Concat([new StatusVariantDocument { Id = "custom-x", Name = "Custom" }]).ToList();
        var withCustom = CatalogScopeDataService.Collect(custom);

        Assert.Equal(1, withCustom[FileFormatDataLossCategories.Statuses]);
    }

    private static List<StatusVariantDocument> Defaults() =>
        new StatusVariantDocumentRepository().CreateDefaultEntries().ToList();
}

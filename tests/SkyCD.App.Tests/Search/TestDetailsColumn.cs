using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using SkyCD.SDK.UI.Catalog.Columns;
using SkyCD.SDK.UI.Catalog.Columns.Exceptions;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.App.Tests;

internal sealed record TestDetailsColumn(string Key, string Title,
    Func<CatalogComparisonMethod, string, Expression<Func<CatalogItem, bool>>?> Filter) : IDetailsColumn
{
    public int Order => 0;
    public IReadOnlyCollection<CatalogComparisonMethod> SupportedExpressions { get; init; } = [];
    public string? GetValue(CatalogItem item) => null;
    public Expression<Func<CatalogItem, bool>> BuildFilter(CatalogComparisonMethod comparisonMethod, string searchTerm) =>
        Filter(comparisonMethod, searchTerm) ?? throw new UnsupportedCatalogComparisonException(comparisonMethod);
}

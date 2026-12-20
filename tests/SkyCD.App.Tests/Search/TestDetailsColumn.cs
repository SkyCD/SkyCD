using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Catalog.Exceptions;
using SkyCD.SDK.Models;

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

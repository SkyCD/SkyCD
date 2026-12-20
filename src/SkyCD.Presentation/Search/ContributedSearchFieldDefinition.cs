using System;
using SkyCD.Documents;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Catalog.Exceptions;
using SkyCD.SDK.Models;

namespace SkyCD.Presentation.Search;

/// <summary>Builds a host search filter from a plugin column or a host-owned field.</summary>
public sealed record ContributedSearchFieldDefinition(string Key,
    Func<CatalogComparisonMethod, string, Func<CatalogDocument, bool>?> BuildFilter)
{
    public ContributedSearchFieldDefinition(IDetailsColumn column, Func<CatalogDocument, CatalogItem> projectItem)
        : this(column.Key, (comparison, term) =>
        {
            try
            {
                var filter = column.BuildFilter(comparison, term).Compile();
                return document => filter(projectItem(document));
            }
            catch (UnsupportedCatalogComparisonException)
            {
                return null;
            }
        })
    {
    }
}

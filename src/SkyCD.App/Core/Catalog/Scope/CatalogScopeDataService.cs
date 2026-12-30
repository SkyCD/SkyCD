using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.SDK.FileFormats.DataLoss;

namespace SkyCD.Core.Catalog.Scope;

/// <summary>Collects host-owned catalog-scope data that file formats may be unable to store.</summary>
public static class CatalogScopeDataService
{
    internal static FileFormatDataLossCollection Collect(RepositoryManager repositories) =>
        Collect(((StatusVariantDocumentRepository)repositories.For<StatusVariantDocument>()).GetOrdered());

    public static FileFormatDataLossCollection Collect(IReadOnlyList<StatusVariantDocument> statuses)
    {
        var defaults = new HashSet<string>(
            new StatusVariantDocumentRepository().CreateDefaultEntries()
                .Select(status => status.Id), StringComparer.OrdinalIgnoreCase);
        var loss = new FileFormatDataLossCollection();
        loss.Add(FileFormatDataLossCategories.Statuses, statuses.LongCount(status => !defaults.Contains(status.Id)));
        return loss;
    }
}

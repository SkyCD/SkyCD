using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Managers;

/// <summary>Exposes records already in memory through the catalog read contract.</summary>
public sealed class CatalogRecordCollection(IEnumerable<CatalogRecord> records) : ICatalogReadRepository
{
    public IQueryable<CatalogRecord> QueryDocuments() => new ProjectedCatalogQuery<CatalogRecord>(records.AsQueryable(),
        static record => record);
}

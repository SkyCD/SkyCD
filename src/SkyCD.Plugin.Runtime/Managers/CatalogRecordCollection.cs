using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Properties;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Managers;

/// <summary>Exposes records already in memory through the catalog repository contract.</summary>
public sealed class CatalogRecordCollection(IEnumerable<CatalogRecord> records,
    PropertiesCollection? properties = null) : ICatalogRepository, ICatalogItemRepository
{
    public string Id => string.Empty;

    public PropertiesCollection Properties { get; } = properties ?? new PropertiesCollection();

    public ICatalogItemRepository Items => this;

    public IQueryable<CatalogRecord> QueryDocuments() => new ProjectedCatalogQuery<CatalogRecord>(records.AsQueryable(),
        static record => record);

    public Task SavePropertiesAsync(PropertiesCollection properties,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task ReplaceDocumentsAsync(IAsyncEnumerable<CatalogRecord> documents,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task UpsertAsync(ICatalogMediaToken token, CatalogRecord record,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task DeleteAsync(ICatalogMediaToken token, string sourceRecordId,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public void Dispose()
    {
    }
}

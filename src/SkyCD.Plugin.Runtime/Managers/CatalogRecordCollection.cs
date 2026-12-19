using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Properties;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Managers;

/// <summary>Exposes records already in memory through the catalog contract.</summary>
public sealed class CatalogRecordCollection : ICatalog, ICatalogItems, IAsyncEnumerable<CatalogRecord>
{
    private readonly ProjectedCatalogQuery<CatalogRecord> query;

    public CatalogRecordCollection(IEnumerable<CatalogRecord> records, PropertiesCollection? properties = null)
    {
        Properties = properties ?? new PropertiesCollection();
        query = new ProjectedCatalogQuery<CatalogRecord>(records.AsQueryable(), static record => record);
    }

    public string Id => string.Empty;

    public PropertiesCollection Properties { get; }

    public ICatalogItems Items => this;

    public Type ElementType => query.ElementType;
    public Expression Expression => query.Expression;
    public IQueryProvider Provider => query.Provider;
    public IEnumerator<CatalogRecord> GetEnumerator() => query.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public IAsyncEnumerator<CatalogRecord> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        query.GetAsyncEnumerator(cancellationToken);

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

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
using SkyCD.SDK.Models;

namespace SkyCD.Plugin.Runtime.Managers;

/// <summary>Exposes items already in memory through the catalog contract.</summary>
public sealed class CatalogItemCollection : ICatalog, ICatalogItemsCollection, IAsyncEnumerable<CatalogItem>
{
    private readonly ProjectedCatalogQuery<CatalogItem> query;

    public CatalogItemCollection(IEnumerable<CatalogItem> records, PropertiesCollection? properties = null)
    {
        Properties = properties ?? new PropertiesCollection();
        query = new ProjectedCatalogQuery<CatalogItem>(records.AsQueryable(), static record => record);
    }

    public string Id => string.Empty;

    public PropertiesCollection Properties { get; }

    public ICatalogItemsCollection Items => this;

    public Type ElementType => query.ElementType;
    public Expression Expression => query.Expression;
    public IQueryProvider Provider => query.Provider;
    public IEnumerator<CatalogItem> GetEnumerator() => query.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public IAsyncEnumerator<CatalogItem> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        query.GetAsyncEnumerator(cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task ReplaceAsync(IAsyncEnumerable<CatalogItem> documents,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task UpsertAsync(ICatalogMediaToken token, CatalogItem record,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task DeleteAsync(ICatalogMediaToken token, string sourceRecordId,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public void Dispose()
    {
    }
}

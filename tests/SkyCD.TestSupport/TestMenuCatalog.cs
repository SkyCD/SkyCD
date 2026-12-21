using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Properties;

namespace SkyCD.TestSupport;

public sealed class TestMenuCatalog(params CatalogItem[] items) : ICatalog, ICatalogItemsCollection
{
    private readonly IQueryable<CatalogItem> query = items.AsQueryable();
    public string Id => "catalog";
    public PropertiesCollection Properties { get; } = new();
    public ICatalogItemsCollection Items => this;
    public event EventHandler<CatalogItem>? Changed { add { } remove { } }
    public Type ElementType => query.ElementType;
    public Expression Expression => query.Expression;
    public IQueryProvider Provider => query.Provider;
    public IEnumerator<CatalogItem> GetEnumerator() => query.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public Task ReplaceAsync(IAsyncEnumerable<CatalogItem> documents, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public void Dispose() { }
}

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

namespace SkyCD.Presentation.Catalog;

/// <summary>Read-only catalog projection for view models created without the application catalog host.</summary>
internal sealed class MenuCatalogSnapshot(IReadOnlyCollection<CatalogItem> items, string? fileFormatId) : ICatalog, ICatalogItemsCollection
{
    private readonly IQueryable<CatalogItem> query = items.AsQueryable();
    public string Id => "catalog";
    public string? FileFormatId => fileFormatId;
    public PropertiesCollection Properties { get; } = new();
    public ICatalogItemsCollection Items => this;
    public event EventHandler<CatalogItem>? Changed { add { } remove { } }
    bool ICollection<CatalogItem>.IsReadOnly => true;
    public Type ElementType => query.ElementType;
    public Expression Expression => query.Expression;
    public IQueryProvider Provider => query.Provider;
    public IEnumerator<CatalogItem> GetEnumerator() => query.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public Task ReplaceAsync(IAsyncEnumerable<CatalogItem> documents, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
    public Task SaveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public void Dispose() { }
}

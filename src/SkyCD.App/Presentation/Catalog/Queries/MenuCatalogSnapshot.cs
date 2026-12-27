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
internal sealed class MenuCatalogSnapshot(Func<IReadOnlyCollection<CatalogItem>> items, string? fileFormatId) : ICatalog, ICatalogItemsCollection
{
    private readonly Lazy<IQueryable<CatalogItem>> query = new(() => items().AsQueryable());

    public MenuCatalogSnapshot(IReadOnlyCollection<CatalogItem> items, string? fileFormatId)
        : this(() => items, fileFormatId)
    {
    }
    public string Id => "catalog";
    public string? FileFormatId => fileFormatId;
    public PropertiesCollection Properties { get; } = new();
    public ICatalogItemsCollection Items => this;
    public event EventHandler<CatalogItem>? Changed { add { } remove { } }
    bool ICollection<CatalogItem>.IsReadOnly => true;
    public Type ElementType => query.Value.ElementType;
    public Expression Expression => query.Value.Expression;
    public IQueryProvider Provider => query.Value.Provider;
    public IEnumerator<CatalogItem> GetEnumerator() => query.Value.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public Task ReplaceAsync(IAsyncEnumerable<CatalogItem> documents, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
    public Task SaveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public void Dispose() { }
}

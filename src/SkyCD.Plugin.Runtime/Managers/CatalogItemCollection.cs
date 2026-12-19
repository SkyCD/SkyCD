using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Collections;
using SkyCD.SDK.Properties;
using SkyCD.SDK.Services;
using SkyCD.SDK.Models;

namespace SkyCD.Plugin.Runtime.Managers;

/// <summary>Exposes an in-memory catalog through the catalog contract.</summary>
public sealed class CatalogItemCollection : ICatalog, ICatalogItemsCollection, IAsyncEnumerable<CatalogItem>
{
    private readonly List<CatalogItem> records;
    private readonly ProjectedCatalogQuery<CatalogItem> query;

    public CatalogItemCollection(IEnumerable<CatalogItem> records, PropertiesCollection? properties = null,
        string? fileName = null, string? fileFormatId = null)
    {
        this.records = [.. records];
        Properties = properties ?? new PropertiesCollection();
        FileName = fileName;
        FileFormatId = fileFormatId;
        query = new ProjectedCatalogQuery<CatalogItem>(this.records.AsQueryable(), static record => record);
    }

    public string Id => string.Empty;

    public string? FileName { get; }

    public string? FileFormatId { get; }

    public bool HasUnsavedChanges => false;

    public PropertiesCollection Properties { get; }

    public ICatalogItemsCollection Items => this;

    public Type ElementType => query.ElementType;
    public Expression Expression => query.Expression;
    public IQueryProvider Provider => query.Provider;
    public IEnumerator<CatalogItem> GetEnumerator() => query.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public IAsyncEnumerator<CatalogItem> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        query.GetAsyncEnumerator(cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public async Task ReplaceAsync(IAsyncEnumerable<CatalogItem> documents,
        CancellationToken cancellationToken = default)
    {
        var replacement = new List<CatalogItem>();
        await foreach (var record in documents.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            replacement.Add(record);
        }

        records.Clear();
        records.AddRange(replacement);
    }

    public Task UpsertAsync(ICatalogMediaToken token, CatalogItem record,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task DeleteAsync(ICatalogMediaToken token, string sourceRecordId,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public void Dispose()
    {
    }
}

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
    private readonly InMemoryActionLogCollection actionLog = new();
    public IActionLogCollection ActionLog => actionLog;
    public event EventHandler<CatalogItem>? Changed;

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

        cancellationToken.ThrowIfCancellationRequested();
        var previous = records.ToDictionary(item => item.Id);
        var next = replacement.ToDictionary(item => item.Id);
        var changed = replacement.Where(item => !previous.TryGetValue(item.Id, out var old) || old != item)
            .Concat(records.Where(item => !next.ContainsKey(item.Id))).ToArray();
        records.Clear();
        records.AddRange(replacement);
        actionLog.AppendRange(changed.Select(item => new ActionLogItem(
            Guid.NewGuid().ToString("N"), typeof(CatalogItem), item.Id, DateTime.UtcNow, null,
            !next.ContainsKey(item.Id) ? ActionLogOperation.Deleted :
                previous.ContainsKey(item.Id) ? ActionLogOperation.Replaced : ActionLogOperation.Created, "items")));
        foreach (var item in changed) Changed?.Invoke(this, item);
    }



    public void Dispose()
    {
    }
}

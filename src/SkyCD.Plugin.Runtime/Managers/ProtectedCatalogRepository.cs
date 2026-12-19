using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Collections;
using SkyCD.SDK.Properties;
using SkyCD.SDK.Services;
using SkyCD.SDK.Models;

namespace SkyCD.Plugin.Runtime.Managers;

internal sealed class ProtectedCatalogRepository(ICatalog source) : ICatalog, ICatalogItemsCollection, IAsyncEnumerable<CatalogItem>
{
    private readonly ProjectedCatalogQuery<CatalogItem> query =
        new(source.Items, Protect);
    private readonly PropertiesCollection properties = ProtectProperties(source.Properties);

    public string Id => source.Id;

    public string? FileName => source.FileName;

    public string? FileFormatId => source.FileFormatId;

    public bool HasUnsavedChanges => source.HasUnsavedChanges;

    public PropertiesCollection Properties => properties;

    public ICatalogItemsCollection Items => this;

    bool ICollection<CatalogItem>.IsReadOnly => true;

    public Type ElementType => query.ElementType;
    public Expression Expression => query.Expression;
    public IQueryProvider Provider => query.Provider;
    public IEnumerator<CatalogItem> GetEnumerator() => query.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public IAsyncEnumerator<CatalogItem> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        query.GetAsyncEnumerator(cancellationToken);

    public async IAsyncEnumerable<CatalogItem> GetAll(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var record in source.Items.GetAll(cancellationToken).WithCancellation(cancellationToken)
                           .ConfigureAwait(false))
        {
            yield return Protect(record);
        }
    }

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

    private static PropertiesCollection ProtectProperties(PropertiesCollection source)
    {
        var protectedProperties = new PropertiesCollection(source);
        foreach (var (name, value) in source)
        {
            var protectedValue = EncryptedPropertyService.Instance.PrepareCatalogScopeProperty(name, value);
            if (!ReferenceEquals(protectedValue, value))
            {
                protectedProperties[name] = protectedValue;
            }
        }

        return protectedProperties;
    }

    private static CatalogItem Protect(CatalogItem record)
    {
        Dictionary<string, object?>? protectedProperties = null;
        foreach (var (name, value) in record.Properties)
        {
            var protectedValue = EncryptedPropertyService.Instance.PrepareCatalogProperty(name, value);
            if (!ReferenceEquals(protectedValue, value))
            {
                protectedProperties ??= new Dictionary<string, object?>(record.Properties, System.StringComparer.Ordinal);
                protectedProperties[name] = protectedValue;
            }
        }

        return protectedProperties is null ? record : record with { Properties = new PropertiesCollection(protectedProperties) };
    }
}

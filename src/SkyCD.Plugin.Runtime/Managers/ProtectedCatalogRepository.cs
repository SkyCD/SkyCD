using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Properties;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Managers;

internal sealed class ProtectedCatalogRepository(ICatalogRepository source) : ICatalogRepository, ICatalogItemRepository
{
    public string Id => source.Id;

    public PropertiesCollection Properties
    {
        get
        {
            var protectedProperties = new PropertiesCollection(source.Properties);
            foreach (var (name, value) in source.Properties)
            {
                var protectedValue = EncryptedPropertyService.Instance.PrepareCatalogScopeProperty(name, value);
                if (!ReferenceEquals(protectedValue, value))
                {
                    protectedProperties[name] = protectedValue;
                }
            }

            return protectedProperties;
        }
    }

    public ICatalogItemRepository Items => this;

    public IQueryable<CatalogRecord> QueryDocuments() =>
        new ProjectedCatalogQuery<CatalogRecord>(source.Items.QueryDocuments(), Protect);

    public async IAsyncEnumerable<CatalogRecord> ReadDocumentsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var record in source.Items.ReadDocumentsAsync(cancellationToken).WithCancellation(cancellationToken)
                           .ConfigureAwait(false))
        {
            yield return Protect(record);
        }
    }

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

    private static CatalogRecord Protect(CatalogRecord record)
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

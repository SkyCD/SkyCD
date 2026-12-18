using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Managers;

internal sealed class ProtectedCatalogReadRepository(ICatalogReadRepository source) : ICatalogReadRepository
{
    public IQueryable<CatalogRecord> QueryDocuments() => new ProjectedCatalogQuery<CatalogRecord>(source.QueryDocuments(), Protect);

    public async IAsyncEnumerable<CatalogRecord> ReadDocumentsAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var record in source.ReadDocumentsAsync(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            yield return Protect(record);
        }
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

        return protectedProperties is null ? record : record with { Properties = new SkyCD.SDK.Properties.PropertiesCollection(protectedProperties) };
    }
}

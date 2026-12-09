using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SkyCD.Couchbase;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogSnapshotReader(OpenCatalogState catalog)
{
    public IAsyncEnumerable<CatalogRecord> Read(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var repository = catalog.Repository;
        if (repository is null)
        {
            return AsyncEnumerable.Empty<CatalogRecord>();
        }

        var snapshot = DatabaseGate.Run(repository.Collection.Database,
            () => ReferenceEquals(catalog.Repository, repository)
                ? repository.GetAll().Select(entry => CatalogRecordProjection.Read(entry)).ToArray()
                : []);
        return snapshot.ToAsyncEnumerable();
    }
}

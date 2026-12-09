using System;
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

        var snapshot = DatabaseGate.Run<CatalogRecord[]>(repository.Collection.Database, () =>
        {
            if (!ReferenceEquals(catalog.Repository, repository))
            {
                return [];
            }

            var entries = repository.GetAll();
            var byId = entries.ToDictionary(static entry => entry.Id, StringComparer.Ordinal);
            return entries.Select(entry => CatalogRecordProjection.Read(entry) with
            {
                Path = CatalogEntryProjection.BuildPath(entry, byId)
            }).ToArray();
        });
        return snapshot.ToAsyncEnumerable();
    }
}

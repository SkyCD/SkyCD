using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Services;

namespace SkyCD.Presentation.Catalog;

internal sealed class SnapshotCatalogRepository(
    CatalogQueryProvider provider, string? catalogPath, bool isTemporary,
    IReadOnlyDictionary<string, object?>? metadata) : IReadOnlyCatalogRepository
{
    public string? CatalogPath { get; } = catalogPath;

    public bool IsTemporary { get; } = isTemporary;

    public IReadOnlyDictionary<string, object?>? Metadata { get; } = metadata;

    public IQueryable<CatalogRecord> QueryDocuments() => new CatalogDocumentQuery<CatalogRecord>(provider, null);

    public IAsyncEnumerable<CatalogRecord> ReadDocumentsAsync(CancellationToken cancellationToken = default) =>
        (IAsyncEnumerable<CatalogRecord>)QueryDocuments();
}

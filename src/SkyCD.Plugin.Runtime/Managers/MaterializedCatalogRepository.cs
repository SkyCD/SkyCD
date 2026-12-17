using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Managers;

/// <summary>Read-only output view over records already projected for one save, export, or split part.</summary>
public sealed class MaterializedCatalogRepository : IReadOnlyCatalogRepository
{
    private readonly IReadOnlyList<CatalogRecord> records;

    public MaterializedCatalogRepository(IEnumerable<CatalogRecord> records, string? catalogPath, bool isTemporary,
        IReadOnlyDictionary<string, object?>? metadata)
    {
        this.records = records as IReadOnlyList<CatalogRecord> ?? records.ToArray();
        CatalogPath = catalogPath;
        IsTemporary = isTemporary;
        Metadata = metadata;
    }

    public string? CatalogPath { get; }

    public bool IsTemporary { get; }

    public IReadOnlyDictionary<string, object?>? Metadata { get; }

    public IQueryable<CatalogRecord> QueryDocuments() => records.AsQueryable();

    public async IAsyncEnumerable<CatalogRecord> ReadDocumentsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var record in records)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return record;
            await Task.Yield();
        }
    }
}

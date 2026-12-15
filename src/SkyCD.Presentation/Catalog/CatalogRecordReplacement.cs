using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Exceptions;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogRecordReplacement(OpenCatalogState catalog)
{
    public async Task ReplaceAsync(IAsyncEnumerable<CatalogRecord> records, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(records);
        var repository = catalog.Repository ?? throw new InvalidCatalogMediaTokenException();
        var generation = catalog.Generation;
        var staged = new Dictionary<string, CatalogDocument>(StringComparer.Ordinal);
        await foreach (var record in records.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (record is null || string.IsNullOrWhiteSpace(record.Id) || string.IsNullOrWhiteSpace(record.Name) ||
                record.Properties is null || record.Size < 0 || !Enum.IsDefined(record.Kind) ||
                !Enum.IsDefined(record.ContentsState) ||
                record.SourceType is not null && record.Kind != CatalogRecordKind.Folder ||
                !staged.TryAdd(record.Id, CatalogRecordProjection.Import(record)))
            {
                throw new InvalidCatalogRecordStreamException();
            }
        }

        ValidateHierarchy(staged, cancellationToken);
        var database = repository.Collection.Database;
        DatabaseGate.Run(database, () =>
        {
            if (catalog.Generation != generation || !ReferenceEquals(catalog.Repository, repository))
            {
                throw new InvalidCatalogMediaTokenException();
            }

            try
            {
                DatabaseGate.InBatch(database, () => WriteInBatch(repository, staged.Values, cancellationToken));
                catalog.AdvanceGeneration();
            }
            finally
            {
                repository.InvalidateSnapshot();
            }
        });
    }

    internal static void WriteInBatch(CatalogDocumentRepository repository,
        IReadOnlyCollection<CatalogDocument> documents, CancellationToken cancellationToken,
        IProgress<int>? progress = null)
    {
        var existing = repository.GetAll();
        var total = Math.Max(1L, (long)existing.Count + documents.Count);
        var processed = 0L;
        foreach (var document in existing)
        {
            cancellationToken.ThrowIfCancellationRequested();
            repository.Delete(document.Id);
            progress?.Report((int)(++processed * 90 / total));
        }

        repository.InvalidateSnapshot();
        foreach (var document in documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            repository.Save(document.Id, document);
            progress?.Report((int)(++processed * 90 / total));
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private static void ValidateHierarchy(Dictionary<string, CatalogDocument> staged,
        CancellationToken cancellationToken)
    {
        var validated = new HashSet<string>(StringComparer.Ordinal);
        foreach (var document in staged.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var current = document;
            while (!validated.Contains(current.Id))
            {
                if (!visited.Add(current.Id))
                {
                    throw new InvalidCatalogRecordStreamException();
                }

                if (current.ParentId is null)
                {
                    break;
                }

                if (!staged.TryGetValue(current.ParentId, out var parent) || !DropDestination.IsContainer(parent.Type))
                {
                    throw new InvalidCatalogRecordStreamException();
                }

                current = parent;
            }

            validated.UnionWith(visited);
        }
    }
}

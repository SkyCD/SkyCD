using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite;
using Couchbase.Lite.Query;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogSnapshotReader(OpenCatalogState catalog,
    Func<IReadOnlySet<string>>? resolveSecretNames = null)
{
    private static readonly ConditionalWeakTable<CatalogRecord, Capture> Captures = new();

    internal sealed record Capture(CatalogDocumentRepository Repository, int Generation,
        IReadOnlyDictionary<string, CatalogDocument> Documents);

    internal static Capture? GetCapture(CatalogRecord record) =>
        Captures.TryGetValue(record, out var capture) ? capture : null;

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

            var generation = catalog.Generation;
            var entries = repository.GetAll().ToDictionary(entry => entry.Id, CopyDocument, StringComparer.Ordinal);
            var records = CaptureRecords(entries, resolveSecretNames?.Invoke(), cancellationToken);
            var capture = new Capture(repository, generation, entries);
            foreach (var record in records)
            {
                Captures.Add(record, capture);
            }

            return records;
        });
        return Enumerate(snapshot, cancellationToken);
    }

    public Task<IReadOnlyList<CatalogRecord>> ReadQueryAsync(Func<Collection, IQuery> createQuery,
        CancellationToken cancellationToken)
    {
        var repository = catalog.Repository;
        var generation = catalog.Generation;
        if (repository is null)
        {
            return Task.FromResult<IReadOnlyList<CatalogRecord>>([]);
        }

        return Task.Run(() => DatabaseGate.Run<IReadOnlyList<CatalogRecord>>(repository.Collection.Database, () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ReferenceEquals(catalog.Repository, repository) || catalog.Generation != generation)
            {
                return [];
            }

            var documents = new Dictionary<string, CatalogDocument>(StringComparer.Ordinal);
            var records = new List<CatalogRecord>();
            var secretNames = resolveSecretNames?.Invoke();
            using var query = createQuery(repository.Collection);
            using var results = query.Execute();
            var capture = new Capture(repository, generation, documents);
            foreach (var row in results)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (row.GetString("id") is not { } id || ReadDocument(id) is not { } document)
                {
                    continue;
                }

                // Fetch only ancestors needed to project the result page's virtual paths.
                var parentId = document.ParentId;
                for (var depth = 1; depth < 256 && !string.IsNullOrWhiteSpace(parentId)
                    && ReadDocument(parentId) is { } parent; depth++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    parentId = parent.ParentId;
                }

                var record = CatalogRecordProjection.Read(document, secretNames: secretNames, copyPropertyValues: true) with
                {
                    Path = CatalogEntryProjection.BuildPath(document, documents)
                };
                Captures.Add(record, capture);
                records.Add(record);
            }

            return records.AsReadOnly();

            CatalogDocument? ReadDocument(string id)
            {
                if (!documents.TryGetValue(id, out var document) && repository.Get(id) is { } stored)
                {
                    document = CopyDocument(stored);
                    documents.Add(id, document);
                }

                return document;
            }
        }), cancellationToken);
    }

    private static CatalogDocument CopyDocument(CatalogDocument document) =>
        document.WithProperties(new PropertiesCollection(document.Properties.ToDictionary(
            property => property.Key, property => property.Value is Blob ? property.Value : CatalogRecordProjection.CopyPropertyValue(property.Value),
            StringComparer.Ordinal)));

    internal static CatalogRecord[] CaptureRecords(IReadOnlyDictionary<string, CatalogDocument> documents,
        IReadOnlySet<string>? secretNames, CancellationToken cancellationToken)
    {
        var records = new List<CatalogRecord>(documents.Count);
        foreach (var document in documents.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            records.Add(CatalogRecordProjection.Read(document, secretNames: secretNames, copyPropertyValues: true) with
            {
                Path = CatalogEntryProjection.BuildPath(document, documents)
            });
        }

        return records.ToArray();
    }

    internal static async IAsyncEnumerable<CatalogRecord> Enumerate(CatalogRecord[] records,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var record in records.ToAsyncEnumerable().WithCancellation(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return record;
        }
    }
}

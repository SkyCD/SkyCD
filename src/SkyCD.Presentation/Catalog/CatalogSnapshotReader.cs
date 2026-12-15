using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite;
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

    internal async Task<CatalogRecord?> GetDocumentAsync(string id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var generation = catalog.Generation;
        var repository = catalog.Repository;
        if (repository is null)
        {
            return null;
        }

        // Couchbase Lite's document lookup is synchronous, so run it off the caller's context.
        var record = await Task.Run(() => DatabaseGate.Run<CatalogRecord?>(repository.Collection.Database, () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return catalog.Generation == generation && ReferenceEquals(catalog.Repository, repository) &&
                   repository.Get(id) is { } document
                ? CatalogRecordProjection.Read(document, secretNames: resolveSecretNames?.Invoke(), copyPropertyValues: true)
                : null;
        }), cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        return catalog.Generation == generation ? record : null;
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

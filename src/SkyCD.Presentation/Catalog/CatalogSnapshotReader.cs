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

    public T ReadQuery<T>(Func<Collection, IQuery> createQuery,
        Func<CatalogDocumentRepository, int, IResultSet, T> project, T emptyResult,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var repository = catalog.Repository;
        var generation = catalog.Generation;
        if (repository is null)
        {
            return emptyResult;
        }

        return DatabaseGate.Run(repository.Collection.Database, () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ReferenceEquals(catalog.Repository, repository) || catalog.Generation != generation)
            {
                return emptyResult;
            }

            using var query = createQuery(repository.Collection);
            using var results = query.Execute();
            cancellationToken.ThrowIfCancellationRequested();
            return project(repository, generation, results);
        });
    }

    public IReadOnlyList<CatalogRecord> ReadQueryRecords(Func<Collection, IQuery> createQuery,
        CancellationToken cancellationToken) =>
        ReadQuery<IReadOnlyList<CatalogRecord>>(createQuery,
            (repository, generation, results) => ProjectRecords(repository, generation, results, cancellationToken),
            [], cancellationToken);

    private IReadOnlyList<CatalogRecord> ProjectRecords(CatalogDocumentRepository repository, int generation,
        IResultSet results, CancellationToken cancellationToken)
    {
        var matches = repository.ReadQueryResults(results, cancellationToken);
        var documents = matches.ToDictionary(entry => entry.Id, CopyDocument, StringComparer.Ordinal);
        var records = new List<CatalogRecord>(matches.Count);
        var secretNames = resolveSecretNames?.Invoke();
        var capture = new Capture(repository, generation, documents);
        foreach (var match in matches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var document = documents[match.Id];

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
    }

    private static CatalogDocument CopyDocument(CatalogDocument document) =>
        document.WithProperties(new PropertiesCollection(document.Properties.ToDictionary(
            property => property.Key, property => property.Value is Blob ? property.Value : CatalogRecordProjection.CopyPropertyValue(property.Value),
            StringComparer.Ordinal)));
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Writing;
using Couchbase.Lite;
using Couchbase.Lite.Query;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;

using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogSnapshotReader(OpenCatalogState catalog,
    Func<IReadOnlySet<string>>? resolveSecretNames = null, int? boundGeneration = null, Func<bool>? isAvailable = null, Func<CatalogDocument, CatalogItem>? projectRecord = null,
    Action? verifySource = null,
    Func<CatalogItem, CatalogDocumentRepository, int, CatalogItem>? bindItem = null,
    Action? verifyAccess = null)
{
    private static readonly ConditionalWeakTable<CatalogItem, Capture> Captures = new();

    internal sealed record Capture(OpenCatalogState State, CatalogDocumentRepository Repository, int Generation,
        IReadOnlyDictionary<string, CatalogDocument> Documents);

    internal static Capture? GetCapture(CatalogItem record) =>
        Captures.TryGetValue(record, out var capture) ? capture : null;

    internal string ValidateTextProperty(string name) =>
        CatalogItemPropertyStore.ValidateTextProperty(name, resolveSecretNames?.Invoke());

    public T ReadQuery<T>(Func<Collection, IQuery> createQuery,
        Func<CatalogDocumentRepository, int, IResultSet, T> project, T emptyResult,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        verifyAccess?.Invoke();
        ObjectDisposedException.ThrowIf(isAvailable?.Invoke() == false, this);
        var repository = catalog.Repository;
        var generation = catalog.Generation;
        if (repository is null || (boundGeneration.HasValue && boundGeneration.Value != generation))
        {
            verifySource?.Invoke();
            return emptyResult;
        }

        return DatabaseGate.Run(repository.Collection.Database, () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(isAvailable?.Invoke() == false, this);
            verifySource?.Invoke();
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

    public IEnumerable<CatalogItem> ReadQueryRecords(Func<Collection, IQuery> createQuery,
        CancellationToken cancellationToken) =>
        ReadQuery<IEnumerable<CatalogItem>>(createQuery,
            (repository, generation, results) => CaptureRecords(repository, generation, results, cancellationToken),
            [], cancellationToken);

    private IEnumerable<CatalogItem> CaptureRecords(CatalogDocumentRepository repository, int generation,
        IResultSet results, CancellationToken cancellationToken)
    {
        var matches = repository.ReadQueryResults(results, cancellationToken);
        if (projectRecord is not null)
        {
            return matches.Select(projectRecord).ToArray();
        }

        var documents = matches.ToDictionary(entry => entry.Id, CopyDocument, StringComparer.Ordinal);
        var blobRecords = new Dictionary<string, CatalogItem>(StringComparer.Ordinal);
        var secretNames = resolveSecretNames?.Invoke();
        var capture = new Capture(catalog, repository, generation, documents);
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

            // Blob content can require the database, so project those records while it is available.
            if (document.Properties.Values.Any(value => value is Blob))
            {
                blobRecords.Add(document.Id, CatalogItemProjection.Read(document,
                    secretNames: secretNames, copyPropertyValues: true));
            }
        }

        return ProjectRecords();

        IEnumerable<CatalogItem> ProjectRecords()
        {
            foreach (var match in matches)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var document = documents[match.Id];
                var projected = blobRecords.GetValueOrDefault(document.Id) ??
                    CatalogItemProjection.Read(document, secretNames: secretNames, copyPropertyValues: true);
                var record = projected with { Path = CatalogItemProjection.BuildPath(document, documents) };
                if (bindItem is not null)
                {
                    record = bindItem(record, repository, generation);
                }

                Captures.Add(record, capture);
                yield return record;
            }
        }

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

    private static CatalogDocument CopyDocument(CatalogDocument document)
    {
        var properties = new PropertiesCollection(document.Properties);
        var malformed = properties.MalformedTypedPropertyKeys.ToHashSet(StringComparer.Ordinal);
        foreach (var key in properties.Keys.ToArray())
        {
            if (malformed.Contains(key))
            {
                continue;
            }

            var value = properties[key];
            var normalized = CatalogItemProjection.NormalizeStorageContainers(value, depth: 0);
            if (!ReferenceEquals(value, normalized))
            {
                properties[key] = normalized;
            }
        }

        return document.WithProperties(properties);
    }
}

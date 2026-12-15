using SkyCD.Core.Catalog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Couchbase.Lite;
using Couchbase.Lite.Query;
using SkyCD.Database.CouchbaseLite;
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

    public IEnumerable<CatalogRecord> ReadQueryRecords(Func<Collection, IQuery> createQuery,
        CancellationToken cancellationToken, string? pluginId = null) =>
        ReadQuery<IEnumerable<CatalogRecord>>(createQuery,
            (repository, generation, results) => CaptureRecords(repository, generation, results, cancellationToken, pluginId),
            [], cancellationToken);

    private IEnumerable<CatalogRecord> CaptureRecords(CatalogDocumentRepository repository, int generation,
        IResultSet results, CancellationToken cancellationToken, string? pluginId)
    {
        var matches = repository.ReadQueryResults(results, cancellationToken);
        var documents = matches.ToDictionary(entry => entry.Id, CopyDocument, StringComparer.Ordinal);
        var blobRecords = new Dictionary<string, CatalogRecord>(StringComparer.Ordinal);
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

            // Blob content can require the database, so project those records while it is available.
            if (document.Properties.Values.Any(value => value is Blob))
            {
                blobRecords.Add(document.Id, CatalogRecordProjection.Read(document,
                    secretNames: secretNames, copyPropertyValues: true));
            }
        }

        return ProjectRecords();

        IEnumerable<CatalogRecord> ProjectRecords()
        {
            foreach (var match in matches)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var document = documents[match.Id];
                var projected = blobRecords.GetValueOrDefault(document.Id) ??
                    CatalogRecordProjection.Read(document, secretNames: secretNames, copyPropertyValues: true);
                var record = projected with
                {
                    Path = CatalogEntryProjection.BuildPath(document, documents),
                    PluginProperties = ProjectPluginProperties(projected, pluginId)
                };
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

    private static IReadOnlyDictionary<string, string?> ProjectPluginProperties(CatalogRecord record, string? pluginId)
    {
        if (pluginId is null)
        {
            return record.PluginProperties;
        }

        var prefix = CatalogItemPropertyKey.GetPluginPrefix(pluginId);
        return new System.Collections.ObjectModel.ReadOnlyDictionary<string, string?>(
            record.Properties.Where(pair => pair.Value is string && pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                .ToDictionary(pair => pair.Key[prefix.Length..], pair => pair.Value as string, StringComparer.Ordinal));
    }

    private static CatalogDocument CopyDocument(CatalogDocument document) =>
        document.WithProperties(new PropertiesCollection(document.Properties.ToDictionary(
            property => property.Key, property => property.Value is Blob ? property.Value : CatalogRecordProjection.CopyPropertyValue(property.Value),
            StringComparer.Ordinal)));
}

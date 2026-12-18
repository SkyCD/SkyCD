using SkyCD.Core.Catalog;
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
using SkyCD.SDK.Properties;
using SkyCD.Plugin.Runtime.Security;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogRecordReplacement(OpenCatalogState catalog, bool allowArchiveParent = false, IReadOnlyDictionary<string, string?>? originalParents = null, IReadOnlySet<string>? secretNames = null)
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
            if (record is null || string.IsNullOrWhiteSpace(record.Id) || record.Name is null ||
                (!allowArchiveParent && string.IsNullOrWhiteSpace(record.Name)) ||
                record.Properties is null || (!allowArchiveParent && record.Size < 0) || !Enum.IsDefined(record.Kind) ||
                !Enum.IsDefined(record.ContentsState) ||
                record.SourceType is not null && record.Kind != CatalogRecordKind.Folder ||
                !staged.TryAdd(record.Id, Import(record, originalParents?.GetValueOrDefault(record.Id))))
            {
                throw new InvalidCatalogRecordStreamException();
            }
        }

        ValidateHierarchy(staged, cancellationToken, allowArchiveParent);
        var database = repository.Collection.Database;
        DatabaseGate.Run(database, () =>
        {
            if (catalog.Generation != generation || !ReferenceEquals(catalog.Repository, repository))
            {
                throw new InvalidCatalogMediaTokenException();
            }

            try
            {
                DatabaseGate.InBatch(database, () => CatalogImport.WriteEntriesInBatch(repository, staged.Values, cancellationToken));
                catalog.AdvanceGeneration();
            }
            finally
            {
                repository.InvalidateSnapshot();
            }
        });
    }

    private CatalogDocument Import(CatalogRecord record, string? originalParentId)
    {
        var document = CatalogRecordProjection.Import(record, originalParentId);
        if (secretNames is not null && document.Properties.TryGetValue(KnownPropertyKeys.LiveSourceConfiguration, out var configuration))
        {
            document.Properties[KnownPropertyKeys.LiveSourceConfiguration] = CatalogPropertyProtection.ProtectObject(
                KnownPropertyKeys.LiveSourceConfiguration, configuration, secretNames);
        }

        return document;
    }

    private static void ValidateHierarchy(Dictionary<string, CatalogDocument> staged,
        CancellationToken cancellationToken, bool allowArchiveParent)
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

                if (!staged.TryGetValue(current.ParentId, out var parent) || (!DropDestination.IsContainer(parent.Type) &&
                    !(allowArchiveParent && parent.Type == SkyCD.Documents.Enum.CatalogDocumentType.File && parent.ChildrenCount > 0)))
                {
                    throw new InvalidCatalogRecordStreamException();
                }

                current = parent;
            }

            validated.UnionWith(visited);
        }
    }
}

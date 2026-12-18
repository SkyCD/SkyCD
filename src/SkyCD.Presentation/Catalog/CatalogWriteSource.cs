using System;
using System.Collections.Generic;
using System.Linq;
using Couchbase.Lite.Query;
using SkyCD.Core.Catalog;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Services;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Properties;

namespace SkyCD.Presentation.Catalog;

/// <summary>Provides database-backed assessment and output projections for one unchanged working catalog.</summary>
internal sealed class CatalogWriteSource
{
    private readonly OpenCatalogState state;
    private readonly CatalogDocumentRepository documents;
    private readonly int generation;
    private readonly (long Count, long Sequence) version;
    private readonly Action? verifyAccess;

    public CatalogWriteSource(OpenCatalogState state, IReadOnlyList<TagDocument>? tags,
        IReadOnlyList<LocationDocument>? locations, IReadOnlySet<string>? secretNames = null,
        IWorkingCatalogRepository? working = null)
    {
        this.state = state;
        verifyAccess = working is null ? null : working.VerifyAccess;
        verifyAccess?.Invoke();
        documents = state.Repository ?? throw new CatalogSaveSourceChangedException();
        generation = state.Generation;
        version = ReadVersion();
        var locationsById = locations?.ToDictionary(location => location.Id, StringComparer.Ordinal);
        var standalone = working?.IsTemporary == true;
        Assessment = CreateView(document =>
        {
            var row = CatalogSaveSnapshot.BuildRow(document);
            if (!standalone)
                return CatalogRecordProjection.Read(document, secretNames: secretNames,
                    serializeTypedProperties: true) with
                {
                    Path = row.GetValueOrDefault("path") as string
                };

            var output = CatalogWritePreparation.ProjectOutput(document, row, locationsById);
            return output with
            {
                ParentId = document.OriginalParentId ?? output.ParentId,
                Properties = new SkyCD.SDK.Properties.PropertiesCollection(output.Properties.ToDictionary(property => property.Key,
                    property => property.Key == KnownPropertyKeys.LiveSourceConfiguration
                        ? CatalogPropertyProtection.ReadPublicObjectFields(property.Key, property.Value, secretNames)
                        : (secretNames?.Contains(property.Key) == true ||
                        InternetSourceRefreshSettings.IsCredentialStorageProperty(property.Key) ||
                        CatalogPropertyProtection.IsEncrypted(property.Value)) ? "•••" : property.Value,
                    StringComparer.Ordinal))
            };
        }, originalParents: standalone);
        Output = CreateView(document => CatalogWritePreparation.ProjectOutput(document,
            CatalogSaveSnapshot.BuildRow(document), locationsById));
        TypedPropertyLoss = CatalogWritePreparation.TypedPropertyLoss(documents.GetAll());
        var metadata = CatalogWritePreparation.BuildMetadata(tags, locations);
        Metadata = metadata.Count == 0 ? null : metadata;

        ICatalogReadRepository CreateView(Func<CatalogDocument, CatalogRecord> project, bool originalParents = false) => new WriterView(
            new CatalogSnapshotReader(state, secretNames is null ? null : () => secretNames, generation,
                projectRecord: project, verifySource: VerifyCurrent), standalone, originalParents);
    }

    public ICatalogReadRepository Assessment { get; }
    public ICatalogReadRepository Output { get; }
    public IReadOnlyList<FileFormatDataLossItem> TypedPropertyLoss { get; }
    public IReadOnlyDictionary<string, object?>? Metadata { get; }

    public void VerifyCurrent()
    {
        verifyAccess?.Invoke();
        if (!ReferenceEquals(state.Repository, documents) || state.Generation != generation || ReadVersion() != version)
        {
            throw new CatalogSaveSourceChangedException();
        }
    }

    private (long Count, long Sequence) ReadVersion() => DatabaseGate.Run(documents.Collection.Database, () =>
    {
        using var query = QueryBuilder.Select(SelectResult.Expression(Function.Count(Meta.ID)).As("count"),
                SelectResult.Expression(Function.Max(Meta.Sequence)).As("sequence"))
            .From(DataSource.Collection(documents.Collection));
        using var results = query.Execute();
        var row = results.Single();
        return (row.GetLong("count"), row.GetLong("sequence"));
    });

    private sealed class WriterView(CatalogSnapshotReader reader, bool preserveInsertionOrder, bool originalParents) : ICatalogReadRepository
    {
        public IQueryable<CatalogRecord> QueryDocuments() => new CatalogDocumentQuery<CatalogRecord>(
            new CatalogQueryProvider(reader, preserveInsertionOrder: preserveInsertionOrder, originalParents: originalParents), null);
    }
}

using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Scope;
using SkyCD.Core.Catalog.Writing;
using SkyCD.SDK.FileFormats.DataLoss;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite.Query;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;


using SkyCD.SDK.Database.Catalog.Items;

using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Database.Catalog.Properties;
using DocumentProperties = SkyCD.Documents.Collections.PropertiesCollection;
using SdkProperties = SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection;
using SkyCD.SDK.Database.Catalog;

namespace SkyCD.Presentation.Catalog;

/// <summary>Provides database-backed assessment and output projections for one unchanged working catalog.</summary>
internal sealed class CatalogWriteSource
{
    private readonly OpenCatalogState state;
    private readonly CatalogDocumentRepository documents;
    private readonly CatalogPropertiesDocumentRepository? propertiesRepository;
    private readonly DocumentProperties? catalogProperties;
    private readonly int generation;
    private readonly string? fileName;
    private readonly string? sourceFormatId;
    private readonly (long Count, long Sequence) version;
    private readonly (long Count, long Sequence) propertiesVersion;
    private readonly Action? verifyAccess;
    private readonly bool standalone;
    private readonly IReadOnlySet<string>? secretNames;
    private readonly Func<CatalogDocument, CatalogItem> assessmentProjection;
    private readonly Func<CatalogDocument, CatalogItem> outputProjection;
    private readonly SdkProperties assessmentProperties;
    private readonly SdkProperties outputProperties;
    private readonly FileFormatDataLossCollection scopeLoss;

    public CatalogWriteSource(OpenCatalogState state, RepositoryManager repositories,
        IReadOnlySet<string>? secretNames = null, IWorkingCatalogRepository? working = null)
    {
        this.state = state;
        verifyAccess = working is null ? null : working.VerifyAccess;
        generation = state.Generation;
        verifyAccess?.Invoke();
        fileName = state.FileName;
        sourceFormatId = state.FileFormatId;
        documents = state.Repository ?? throw new CatalogSaveSourceChangedException();
        propertiesRepository = state.PropertiesRepository;
        version = ReadVersion(documents.Collection);
        propertiesVersion = propertiesRepository is null ? default : ReadVersion(propertiesRepository.Collection);
        catalogProperties = propertiesRepository?.ReadProperties();
        standalone = working?.IsTemporary == true;
        this.secretNames = secretNames;
        assessmentProjection = document =>
        {
            var row = CatalogSaveSnapshot.BuildRow(document);
            if (!standalone)
                return CatalogItemProjection.Read(document, secretNames: secretNames,
                    serializeTypedProperties: true) with
                {
                    Path = row.GetValueOrDefault("path") as string
                };

            var output = CatalogWritePreparation.ProjectOutput(document, row);
            return output with
            {
                ParentId = document.OriginalParentId ?? output.ParentId,
                Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection(output.Properties.ToDictionary(property => property.Key,
                    property => property.Key == KnownPropertyKeys.LiveSourceConfiguration
                        ? CatalogPropertyProtection.ReadPublicObjectFields(property.Key, property.Value, secretNames)
                        : (secretNames?.Contains(property.Key) == true ||
                        InternetSourceRefreshSettings.IsCredentialStorageProperty(property.Key) ||
                        CatalogPropertyProtection.IsEncrypted(property.Value)) ? "•••" : property.Value,
                    StringComparer.Ordinal))
            };
        };
        outputProjection = document => CatalogWritePreparation.ProjectOutput(document,
            CatalogSaveSnapshot.BuildRow(document));
        assessmentProperties = CatalogWritePreparation.BuildProperties(catalogProperties is null
            ? new SdkProperties()
            : standalone
                ? CatalogPropertiesProjection.ProjectStandaloneForAssessment(catalogProperties, secretNames)
                : CatalogPropertiesProjection.ReadForAssessment(catalogProperties, secretNames));
        outputProperties = CatalogWritePreparation.BuildProperties(catalogProperties is null
            ? new SdkProperties()
            : CatalogPropertiesProjection.ProjectForOutput(catalogProperties));
        scopeLoss = CatalogScopeDataService.Collect(repositories);
        scopeLoss.AddRange(CatalogWritePreparation.TypedPropertyLoss(documents.GetAll(), catalogProperties));
        VerifyCurrent();
    }

    public CatalogWritePlan Prepare(string formatId, bool preserveSourceFormat = false)
    {
        var projectedFormatId = preserveSourceFormat ? sourceFormatId : formatId;
        return new CatalogWritePlan(formatId,
            CreateView(assessmentProjection, originalParents: standalone, assessmentProperties, projectedFormatId),
            CreateView(outputProjection, originalParents: false, outputProperties, projectedFormatId),
            scopeLoss, VerifyCurrent);
    }

    private ICatalog CreateView(Func<CatalogDocument, CatalogItem> project, bool originalParents,
        SdkProperties properties, string? fileFormatId) =>
        new WriterView(new CatalogSnapshotReader(state, secretNames is null ? null : () => secretNames, generation,
            projectRecord: project, verifySource: VerifyCurrent), standalone, originalParents,
            properties, fileName, fileFormatId);

    private void VerifyCurrent()
    {
        verifyAccess?.Invoke();
        if (!ReferenceEquals(state.Repository, documents) || state.Generation != generation ||
            !ReferenceEquals(state.PropertiesRepository, propertiesRepository) ||
            ReadVersion(documents.Collection) != version ||
            propertiesRepository is not null && ReadVersion(propertiesRepository.Collection) != propertiesVersion)
        {
            throw new CatalogSaveSourceChangedException();
        }
    }

    private static (long Count, long Sequence) ReadVersion(Couchbase.Lite.Collection collection) =>
        DatabaseGate.Run(collection.Database, () =>
    {
        using var query = QueryBuilder.Select(SelectResult.Expression(Function.Count(Meta.ID)).As("count"),
                SelectResult.Expression(Function.Max(Meta.Sequence)).As("sequence"))
            .From(DataSource.Collection(collection));
        using var results = query.Execute();
        var row = results.Single();
        return (row.GetLong("count"), row.GetLong("sequence"));
    });

    private sealed class WriterView(CatalogSnapshotReader reader, bool preserveInsertionOrder, bool originalParents,
        SdkProperties properties, string? fileName, string? fileFormatId) : ICatalog, ICatalogItemsCollection, IAsyncEnumerable<CatalogItem>
    {
        public string Id => string.Empty;
        public string? FileName { get; } = fileName;
        public string? FileFormatId { get; } = fileFormatId;
        public bool HasUnsavedChanges => false;
        public SdkProperties Properties { get; } = properties;
        public ICatalogItemsCollection Items => this;
        public event EventHandler<CatalogItem>? Changed { add { } remove { } }
        bool ICollection<CatalogItem>.IsReadOnly => true;

        private IQueryable<CatalogItem>? query;

        private IQueryable<CatalogItem> Queryable => query ??= new CatalogDocumentQuery<CatalogItem>(
            new CatalogQueryProvider(reader, preserveInsertionOrder: preserveInsertionOrder, originalParents: originalParents), null);

        public Type ElementType => typeof(CatalogItem);
        public System.Linq.Expressions.Expression Expression => Queryable.Expression;
        public IQueryProvider Provider => Queryable.Provider;
        public IEnumerator<CatalogItem> GetEnumerator() => Queryable.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncEnumerator<CatalogItem> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            ((IAsyncEnumerable<CatalogItem>)Queryable).GetAsyncEnumerator(cancellationToken);

        public Task SaveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task ReplaceAsync(IAsyncEnumerable<CatalogItem> documents,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();



        public void Dispose()
        {
        }
    }
}

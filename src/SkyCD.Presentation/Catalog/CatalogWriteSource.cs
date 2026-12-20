using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite.Query;
using SkyCD.Core.Catalog;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Collections;
using SkyCD.SDK.Services;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Properties;
using DocumentProperties = SkyCD.Documents.Collections.PropertiesCollection;
using SdkProperties = SkyCD.SDK.Properties.PropertiesCollection;
using SkyCD.SDK.Models;

namespace SkyCD.Presentation.Catalog;

/// <summary>Provides database-backed assessment and output projections for one unchanged working catalog.</summary>
internal sealed class CatalogWriteSource
{
    private readonly OpenCatalogState state;
    private readonly CatalogDocumentRepository documents;
    private readonly CatalogPropertiesDocumentRepository? propertiesRepository;
    private readonly DocumentProperties? catalogProperties;
    private readonly int generation;
    private readonly (long Count, long Sequence) version;
    private readonly (long Count, long Sequence) propertiesVersion;
    private readonly Action? verifyAccess;
    private readonly bool standalone;
    private readonly IReadOnlySet<string>? secretNames;
    private readonly Func<CatalogDocument, CatalogItem> assessmentProjection;
    private readonly Func<CatalogDocument, CatalogItem> outputProjection;
    private readonly SdkProperties assessmentProperties;
    private readonly SdkProperties outputProperties;

    public CatalogWriteSource(OpenCatalogState state, IReadOnlyList<TagDocument>? tags,
        IReadOnlySet<string>? secretNames = null, IWorkingCatalogRepository? working = null)
    {
        this.state = state;
        verifyAccess = working is null ? null : working.VerifyAccess;
        verifyAccess?.Invoke();
        documents = state.Repository ?? throw new CatalogSaveSourceChangedException();
        propertiesRepository = state.PropertiesRepository;
        catalogProperties = propertiesRepository?.ReadProperties();
        generation = state.Generation;
        version = ReadVersion(documents.Collection);
        propertiesVersion = propertiesRepository is null ? default : ReadVersion(propertiesRepository.Collection);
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
                Properties = new SkyCD.SDK.Properties.PropertiesCollection(output.Properties.ToDictionary(property => property.Key,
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
        assessmentProperties = CatalogWritePreparation.BuildProperties(tags, catalogProperties is null
            ? new SdkProperties()
            : standalone
                ? CatalogPropertiesProjection.ProjectStandaloneForAssessment(catalogProperties, secretNames)
                : CatalogPropertiesProjection.ReadForAssessment(catalogProperties, secretNames));
        outputProperties = CatalogWritePreparation.BuildProperties(tags, catalogProperties is null
            ? new SdkProperties()
            : CatalogPropertiesProjection.ProjectForOutput(catalogProperties));
        Assessment = CreateView(assessmentProjection, originalParents: standalone, assessmentProperties, state.FileFormatId);
        Output = CreateView(outputProjection, originalParents: false, outputProperties, state.FileFormatId);
        TypedPropertyLoss = CatalogWritePreparation.TypedPropertyLoss(documents.GetAll(), catalogProperties);
    }

    public ICatalog Assessment { get; }
    public ICatalog Output { get; }
    public IReadOnlyList<FileFormatDataLossItem> TypedPropertyLoss { get; }

    public ICatalog CreateAssessmentView(string? fileFormatId) =>
        CreateView(assessmentProjection, originalParents: standalone, assessmentProperties, fileFormatId);

    public ICatalog CreateOutputView(string? fileFormatId) =>
        CreateView(outputProjection, originalParents: false, outputProperties, fileFormatId);

    private ICatalog CreateView(Func<CatalogDocument, CatalogItem> project, bool originalParents,
        SdkProperties properties, string? fileFormatId) =>
        new WriterView(new CatalogSnapshotReader(state, secretNames is null ? null : () => secretNames, generation,
            projectRecord: project, verifySource: VerifyCurrent), standalone, originalParents,
            properties, state.FileName, fileFormatId);

    public void VerifyCurrent()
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

        public Task UpsertAsync(ICatalogMediaToken token, CatalogItem record,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task DeleteAsync(ICatalogMediaToken token, string sourceRecordId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void Dispose()
        {
        }
    }
}

using SkyCD.Documents.Repository;
using System;
using Couchbase.Lite;
using SkyCD.SDK.Database.ActionLog;
using SkyCD.Database.CouchbaseLite.Repository;

namespace SkyCD.Core.Catalog.Persistence;

/// <summary>Persists catalog-owned records and their action log in the same transaction.</summary>
public abstract class AuditedCatalogRepository<TDocument> : RepositoryBase<TDocument> where TDocument : class, new()
{
    public override void Initialize(Type documentType, string collectionName, Collection collection)
    {
        base.Initialize(documentType, collectionName, collection);
        ActionLogStore.Initialize(collection);
    }

    public override void Save(string id, TDocument value) =>
        Save(id, value, ActionLogOperation.Updated);

    protected void Save(string id, TDocument value, ActionLogOperation existingAction) =>
        ActionLogStore.Mutate(Collection, typeof(TDocument), id, () => base.Save(id, value), existingAction);

    public override bool Delete(string id)
    {
        var deleted = false;
        ActionLogStore.Mutate(Collection, typeof(TDocument), id, () => deleted = base.Delete(id));
        return deleted;
    }
}

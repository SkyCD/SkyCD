using System;
using Couchbase.Lite;
using SkyCD.Database.CouchbaseLite.Repository;

namespace SkyCD.Documents.Repository;

/// <summary>Persists catalog-owned records and their action log in the same transaction.</summary>
public abstract class AuditedCatalogRepository<TDocument> : RepositoryBase<TDocument> where TDocument : class, new()
{
    public override void Initialize(Type documentType, string collectionName, Collection collection)
    {
        base.Initialize(documentType, collectionName, collection);
        CatalogActionLog.Initialize(collection);
    }

    public override void Save(string id, TDocument value) =>
        CatalogActionLog.Mutate(Collection, id, () => base.Save(id, value));

    public override bool Delete(string id)
    {
        var deleted = false;
        CatalogActionLog.Mutate(Collection, id, () => deleted = base.Delete(id));
        return deleted;
    }
}

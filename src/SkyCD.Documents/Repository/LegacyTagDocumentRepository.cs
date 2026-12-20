using SkyCD.Database.CouchbaseLite.Repository;

namespace SkyCD.Documents.Repository;

/// <summary>Reads the retired tag-definition collection solely for migration of existing working catalogs.</summary>
public sealed class LegacyTagDocumentRepository : AuditedCatalogRepository<TagDocument>
{
}

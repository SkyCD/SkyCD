using SkyCD.Database.CouchbaseLite;
using SkyCD.SDK.Database.Catalog;


namespace SkyCD.Presentation.Catalog;

internal interface IWorkingCatalogRepository : ICatalog
{
    OpenCatalogState State { get; }
    RepositoryManager? Repositories { get; }
    bool IsTemporary { get; }
    void VerifyAccess();
}

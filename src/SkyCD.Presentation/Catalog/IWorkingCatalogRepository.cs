using SkyCD.Database.CouchbaseLite;
using SkyCD.SDK.Models;
using SkyCD.SDK.Services;

namespace SkyCD.Presentation.Catalog;

internal interface IWorkingCatalogRepository : ICatalog
{
    OpenCatalogState State { get; }
    RepositoryManager? Repositories { get; }
    bool IsTemporary { get; }
    void VerifyAccess();
}

using System.Collections.Generic;
using SkyCD.Database.CouchbaseLite;
using SkyCD.SDK.Services;

namespace SkyCD.Presentation.Catalog;

internal interface IWorkingCatalogRepository : ICatalogRepository
{
    OpenCatalogState State { get; }
    RepositoryManager? Repositories { get; }
    bool IsTemporary { get; }
    IReadOnlyDictionary<string, string?> OriginalParents { get; }
    void VerifyAccess();
}

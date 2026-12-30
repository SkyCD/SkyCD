using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Scope;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.SDK.FileFormats.DataLoss;
using System;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;

namespace SkyCD.App.PluginHost;

/// <summary>Routes writes for independently addressable working catalogs through the loaded formats.</summary>
public sealed partial class CatalogSaveHostApi(
    RepositoryManager repositories,
    OpenCatalogState openCatalog,
    Func<PluginManager> pluginManager,
    Func<FileFormatManager> formats)
{
    private CatalogScopeSnapshot CaptureScope(RepositoryManager catalogRepositories)
    {
        var items = CatalogScopeDataService.Collect(
            ((StatusVariantDocumentRepository)catalogRepositories.For<StatusVariantDocument>()).GetOrdered());
        return new CatalogScopeSnapshot(items);
    }

    private sealed record CatalogScopeSnapshot(FileFormatDataLossCollection Items);
}

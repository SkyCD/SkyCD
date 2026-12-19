using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Core.Catalog;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Plugins;
using SkyCD.Plugin.Runtime.Security;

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
        var manager = pluginManager();
        var tags = ((TagDocumentRepository)catalogRepositories.For<TagDocument>()).GetOrdered();
        var items = CatalogScopeDataService.Collect(
            ((VirtualCollectionDocumentRepository)catalogRepositories.For<VirtualCollectionDocument>()).GetOrdered(),
            ((StatusVariantDocumentRepository)catalogRepositories.For<StatusVariantDocument>()).GetOrdered(),
            tags, manager.GetCapabilities<ICatalogAuxiliaryDataProvider>());
        return new CatalogScopeSnapshot(items, tags);
    }

    private sealed record CatalogScopeSnapshot(IReadOnlyList<FileFormatDataLossItem> Items,
        IReadOnlyList<TagDocument> Tags);
}

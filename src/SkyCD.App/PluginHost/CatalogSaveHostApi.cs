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
    private CatalogScopeSnapshot CaptureScope(RepositoryManager catalogRepositories, string catalogId)
    {
        var manager = pluginManager();
        var tags = ((TagDocumentRepository)catalogRepositories.For<TagDocument>()).GetOrdered();
        var items = CatalogScopeDataService.Collect(
            ((VirtualCollectionDocumentRepository)catalogRepositories.For<VirtualCollectionDocument>()).GetOrdered(),
            ((StatusVariantDocumentRepository)catalogRepositories.For<StatusVariantDocument>()).GetOrdered(),
            tags, manager.GetCapabilities<ICatalogAuxiliaryDataProvider>());
        return new CatalogScopeSnapshot(items, tags, CollectCatalogMetadata(manager, catalogId));
    }

    internal static string GetCatalogId(OpenCatalogState state)
    {
        const string suffix = "_catalog";
        var name = state.Repository?.Collection.Name;
        return name is not null && name.EndsWith(suffix, StringComparison.Ordinal)
            ? name[..^suffix.Length]
            : state.Identity.Id.ToString("N");
    }

    internal static IReadOnlyDictionary<string, object?>? CollectCatalogMetadata(
        PluginManager manager, string catalogId)
    {
        Dictionary<string, object?>? metadata = null;
        foreach (var provider in manager.GetCapabilities<ICatalogMetadataProvider>())
        {
            IReadOnlyDictionary<string, object?> sections;
            try
            {
                sections = provider.GetCatalogMetadata(catalogId);
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(provider.GetType(), "catalog-metadata", exception);
                continue;
            }

            foreach (var (key, value) in sections)
            {
                metadata ??= new Dictionary<string, object?>(StringComparer.Ordinal);
                metadata[key] = value;
            }
        }

        return metadata is { Count: > 0 } ? metadata : null;
    }

    private sealed record CatalogScopeSnapshot(IReadOnlyList<FileFormatDataLossItem> Items,
        IReadOnlyList<TagDocument> Tags, IReadOnlyDictionary<string, object?>? Metadata);
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.App.PluginHost;

/// <summary>
/// Writes plugin-provided slices of the open catalog through the file formats loaded right now, using the
/// same snapshot, loss assessment and staging write as Save As. The format manager is resolved per call
/// because plugin re-discovery replaces it.
/// </summary>
public sealed partial class CatalogSaveHostApi(
    RepositoryManager repositories,
    OpenCatalogState openCatalog,
    Func<PluginManager> pluginManager,
    Func<FileFormatManager> formats)
{
    private CatalogScopeSnapshot CaptureScope(IReadOnlyDictionary<string, CatalogDocument> capturedDocuments)
    {
        var tags = ((TagDocumentRepository)repositories.For<TagDocument>()).GetOrdered().Select(static tag => new TagDocument { Id = tag.Id, Name = tag.Name }).ToArray();
        var locations = repositories.For<LocationDocument>().GetAll();
        var items = CatalogScopeDataService.Collect(
            ((VirtualCollectionDocumentRepository)repositories.For<VirtualCollectionDocument>()).GetOrdered(),
            ((StatusVariantDocumentRepository)repositories.For<StatusVariantDocument>()).GetOrdered(),
            tags,
            ((AiScanExclusionDocumentRepository)repositories.For<AiScanExclusionDocument>()).GetOrdered(),
            locations,
            pluginManager().GetCapabilities<ICatalogAuxiliaryDataProvider>());
        return new CatalogScopeSnapshot(items.ToArray(), tags, locations, capturedDocuments, formats());
    }

    private sealed class CatalogScopeSnapshot(IList<FileFormatDataLossItem> items, IReadOnlyList<TagDocument> tags,
        IReadOnlyList<LocationDocument> locations, IReadOnlyDictionary<string, CatalogDocument> sourceIndex,
        FileFormatManager formats) : ReadOnlyCollection<FileFormatDataLossItem>(items)
    {
        public IReadOnlyList<TagDocument> Tags { get; } = tags;
        public IReadOnlyList<LocationDocument> Locations { get; } = locations;
        public IReadOnlyDictionary<string, CatalogDocument> SourceIndex { get; } = sourceIndex;
        public FileFormatManager Formats { get; } = formats;
    }

    private static IReadOnlyList<CatalogDocument> ResolveDocuments(IReadOnlyList<CatalogEntry> entries,
        IReadOnlyDictionary<string, CatalogDocument> byId)
    {
        var documents = new List<CatalogDocument>(entries.Count);
        foreach (var entry in entries)
        {
            if (!byId.TryGetValue(entry.Id, out var document))
            {
                throw new CatalogSaveSourceChangedException();
            }

            documents.Add(document);
        }

        return documents;
    }
}

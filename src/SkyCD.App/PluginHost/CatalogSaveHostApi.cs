using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.FileFormats;
using SkyCD.Plugin.Host.Catalog;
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
public sealed class CatalogSaveHostApi(
    RepositoryManager repositories,
    OpenCatalogState openCatalog,
    Func<PluginManager> pluginManager,
    Func<FileFormatManager> formats) : ICatalogSaveHostApi, IPlannedCatalogPartLossAssessment
{
    private readonly ConditionalWeakTable<IReadOnlyList<CatalogDocument>, Dictionary<string, CatalogDocument>>
        snapshotIndexes = new();

    /// <inheritdoc />
    public IReadOnlyList<FileFormatDescriptor> GetRewritableFormats()
    {
        return formats().GetRewritableFormats();
    }

    /// <inheritdoc />
    public string ResolveRewritableFormatId(string? path)
    {
        var rewritable = GetRewritableFormats();
        if (rewritable.Count == 0)
        {
            return string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(path))
        {
            try
            {
                var resolved = formats().ResolveFormatId(null, path, forWrite: true);
                if (rewritable.Any(format =>
                        format.FormatId.Equals(resolved, StringComparison.OrdinalIgnoreCase)))
                {
                    return resolved;
                }
            }
            catch (Exception exception) when (exception is FileFormatHandlerResolutionException
                or UnsupportedFileFormatException)
            {
                // Fall through to the first rewritable format.
            }
        }

        return rewritable[0].FormatId;
    }

    /// <inheritdoc />
    public IReadOnlyList<FileFormatDataLossItem> CollectCatalogScopeItems()
    {
        var tags = ReadTags().Select(static tag => new TagDocument { Id = tag.Id, Name = tag.Name }).ToArray();
        var locations = ReadLocations();
        var items = CatalogScopeDataService.Collect(
            ((VirtualCollectionDocumentRepository)repositories.For<VirtualCollectionDocument>()).GetOrdered(),
            ((StatusVariantDocumentRepository)repositories.For<StatusVariantDocument>()).GetOrdered(),
            tags,
            ((ScanExclusionRuleDocumentRepository)repositories.For<ScanExclusionRuleDocument>()).GetOrdered(),
            ((AiScanExclusionDocumentRepository)repositories.For<AiScanExclusionDocument>()).GetOrdered(),
            locations,
            pluginManager().GetCapabilities<ICatalogAuxiliaryDataProvider>());
        return new CatalogScopeSnapshot(items.ToArray(), tags, locations);
    }

    /// <inheritdoc />
    public IReadOnlyList<FileFormatDataLossItem> AssessDataLoss(
        string formatId,
        string fileName,
        IReadOnlyList<CatalogEntry> entries,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(catalogScopeItems);
        var documents = ResolveDocuments(entries);
        return [.. formats().AssessDataLoss(
            formatId, fileName, CatalogSaveSnapshot.BuildEntries(documents),
            CatalogSaveService.GetLossScopeItems(formatId, catalogScopeItems, ReadTags(catalogScopeItems),
                ReadLocations(catalogScopeItems))),
            .. LegacyAscdPropertyLoss.Assess(formatId, documents)];
    }

    /// <inheritdoc />
    public async Task WriteAsync(
        string formatId,
        string fileName,
        Stream target,
        IReadOnlyList<CatalogEntry> entries,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(catalogScopeItems);
        var documents = ResolveDocuments(entries);
        await formats().WriteAsync(new FileFormatWriteRequest
        {
            FormatId = formatId,
            FileName = fileName,
            Target = target,
            Payload = BuildPayload(formatId, documents, entries, catalogScopeItems),
            CatalogScopeItems = catalogScopeItems
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task WriteFileAsync(
        string formatId,
        string path,
        IReadOnlyList<CatalogEntry> entries,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(catalogScopeItems);
        var documents = ResolveDocuments(entries);
        await formats().WriteFileAsync(
                formatId,
                path,
                BuildPayload(formatId, documents, entries, catalogScopeItems),
                cancellationToken: cancellationToken,
                catalogScopeItems: catalogScopeItems)
            .ConfigureAwait(false);
    }

    public IReadOnlyList<FileFormatDataLossItem> AssessPlannedPartLosses(string formatId,
        IReadOnlyList<IReadOnlyList<CatalogEntry>> parts, CancellationToken cancellationToken)
    {
        if (!LegacyPathCaseCollisions.SupportsFormat(formatId))
        {
            return [];
        }

        var collisions = new LegacyPathCaseCollisions();
        var sizeNames = new LegacySizeNameLoss();
        foreach (var part in parts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var documents = ResolveDocuments(part);
            var rows = CatalogSaveSnapshot.BuildStandaloneRows(formatId, documents, part, GetSourceIndex());
            collisions.AddPart(rows, formatId, cancellationToken);
            sizeNames.AddPart(rows, formatId, cancellationToken);
        }

        var losses = collisions.CreateLossItems();
        return sizeNames.CreateLossItem() is { } sizeLoss ? [.. losses, sizeLoss] : losses;
    }

    private object BuildPayload(string formatId, IReadOnlyList<CatalogDocument> documents,
        IReadOnlyList<CatalogEntry> entries, IReadOnlyList<FileFormatDataLossItem> catalogScopeItems)
    {
        var locations = ReadLocations(catalogScopeItems);
        return CatalogSaveService.BuildPayload(formatId, CatalogSaveSnapshot.BuildStandaloneRows(formatId, documents, entries, GetSourceIndex()),
            ReadTags(catalogScopeItems), locations.Count > 0 ? locations : null);
    }

    private IReadOnlyList<TagDocument> ReadTags(IReadOnlyList<FileFormatDataLossItem>? catalogScopeItems = null) =>
        catalogScopeItems is CatalogScopeSnapshot snapshot
            ? snapshot.Tags
            : ((TagDocumentRepository)repositories.For<TagDocument>()).GetOrdered();

    private IReadOnlyList<LocationDocument> ReadLocations(IReadOnlyList<FileFormatDataLossItem>? catalogScopeItems = null) =>
        catalogScopeItems is CatalogScopeSnapshot snapshot
            ? snapshot.Locations
            : repositories.For<LocationDocument>().GetAll();

    // Keep the definitions paired with the loss descriptors across measurement and the final write.
    private sealed class CatalogScopeSnapshot(IList<FileFormatDataLossItem> items, IReadOnlyList<TagDocument> tags,
        IReadOnlyList<LocationDocument> locations)
        : ReadOnlyCollection<FileFormatDataLossItem>(items)
    {
        public IReadOnlyList<TagDocument> Tags { get; } = tags;
        public IReadOnlyList<LocationDocument> Locations { get; } = locations;
    }

    /// <summary>
    /// Maps the plugin's entry snapshot back to the stored documents, so the written rows keep the fields the
    /// neutral read model does not carry (status, child count, contents state).
    /// </summary>
    private IReadOnlyDictionary<string, CatalogDocument> GetSourceIndex()
    {
        var repository = openCatalog.Repository;
        if (repository is null)
        {
            throw new CatalogSaveSourceChangedException();
        }

        return snapshotIndexes.GetValue(repository.GetAll(), static snapshot =>
            snapshot.ToDictionary(static document => document.Id, StringComparer.Ordinal));
    }

    private IReadOnlyList<CatalogDocument> ResolveDocuments(IReadOnlyList<CatalogEntry> entries)
    {
        var byId = GetSourceIndex();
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

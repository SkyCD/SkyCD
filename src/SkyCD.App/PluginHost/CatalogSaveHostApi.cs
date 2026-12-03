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
using System.Reflection;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Models;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Parsing;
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
    Func<FileFormatManager> formats) : ICatalogSaveHostApi, IPlannedCatalogPartLossAssessment, IElevatedSplitPublication
{
    private readonly ConditionalWeakTable<IReadOnlyList<CatalogDocument>, Dictionary<string, CatalogDocument>>
        snapshotIndexes = new();

    Task<(int PublishedCount, bool CleanupFailed)> IElevatedSplitPublication.PublishSplitElevatedAsync(
        string stagingFolder, string destinationFolder, IReadOnlyList<string> fileNames,
        CancellationToken cancellationToken) =>
        ElevatedSplitPublication.PublishAsync(stagingFolder, destinationFolder, fileNames, cancellationToken);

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
        var sourceRepository = openCatalog.Repository;
        var sourceIndex = sourceRepository is null ? null : GetSourceIndex(sourceRepository);
        return new CatalogScopeSnapshot(items.ToArray(), tags, locations, sourceRepository, sourceIndex, formats());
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
        var sourceIndex = GetRunSourceIndex(catalogScopeItems);
        var documents = ResolveDocuments(entries, sourceIndex);
        var manager = GetRunFormats(catalogScopeItems);
        var preserveExactProperties = CatalogSaveService.SupportsExactProperties(manager, formatId, fileName);
        return [.. manager.AssessDataLoss(
            formatId, fileName, CatalogSaveSnapshot.BuildEntries(documents),
            CatalogSaveService.GetLossScopeItems(formatId, catalogScopeItems, ReadTags(catalogScopeItems),
                ReadLocations(catalogScopeItems))),
            .. LegacyAscdPropertyLoss.Assess(formatId, documents),
            .. CatalogPropertyCollisionLoss.Assess(documents, preserveExactProperties)];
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
        var sourceIndex = GetRunSourceIndex(catalogScopeItems);
        var documents = ResolveDocuments(entries, sourceIndex);
        var manager = GetRunFormats(catalogScopeItems);
        await manager.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = formatId,
            FileName = fileName,
            Target = target,
            Payload = BuildPayload(manager, formatId, fileName, documents, entries, catalogScopeItems, sourceIndex),
            CatalogScopeItems = catalogScopeItems,
            PreserveInputOrder = true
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
        var sourceIndex = GetRunSourceIndex(catalogScopeItems);
        var documents = ResolveDocuments(entries, sourceIndex);
        var manager = GetRunFormats(catalogScopeItems);
        await manager.WriteFileAsync(
                formatId,
                path,
                BuildPayload(manager, formatId, path, documents, entries, catalogScopeItems, sourceIndex),
                overwrite: true,
                preserveInputOrder: true,
                cancellationToken: cancellationToken,
                catalogScopeItems: catalogScopeItems)
            .ConfigureAwait(false);
    }

    public IReadOnlyList<FileFormatDataLossItem> AssessPlannedPartLosses(string formatId,
        IReadOnlyList<IReadOnlyList<CatalogEntry>> parts, CancellationToken cancellationToken) =>
        AssessPlannedPartLosses(formatId, parts, includeSizes: false, GetSourceIndex(), cancellationToken) ?? [];

    public (bool HasExactSizes, IReadOnlyList<FileFormatDataLossItem> Losses)? AssessPlannedPartLossesWithExactSizes(string formatId,
        IReadOnlyList<IReadOnlyList<CatalogEntry>> parts, IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        CancellationToken cancellationToken)
    {
        if (!LegacyPathCaseCollisions.SupportsFormat(formatId) || catalogScopeItems is not CatalogScopeSnapshot snapshot)
        {
            return null;
        }

        var sourceIndex = GetRunSourceIndex(snapshot);
        try
        {
            var provider = snapshot.Formats.GetWriterForFormat(formatId);
            var providerType = provider.GetType();
            var expectedType = formatId.ToLowerInvariant() switch
            {
                "legacy-scd" => "SkyCD.Plugin.FileFormat.LegacySkyCD.LegacyScdPlugin",
                "legacy-cscd" => "SkyCD.Plugin.FileFormat.LegacySkyCD.LegacyCscdPlugin",
                _ => "SkyCD.Plugin.FileFormat.LegacySkyCD.LegacyScdBinaryPlugin"
            };
            // Plugin loading can use a separate assembly load context. Match the first-party
            // assembly and the projection version exposed by the selected writer.
            if (providerType.FullName == expectedType &&
                providerType.Assembly.GetName().Name == "SkyCD.Plugin.FileFormat.LegacySkyCD" &&
                providerType.GetProperty("LegacyFinalSizeProjectionVersion")?.GetValue(provider) is 1 &&
                AssessPlannedPartLosses(formatId, parts, includeSizes: true, sourceIndex, cancellationToken) is { } exact)
            {
                return (true, exact);
            }
        }
        catch (Exception exception) when (exception is FileFormatHandlerResolutionException or IOException
            or InvalidDataException or TargetInvocationException)
        {
            // Keep the whole-catalog warnings whenever exact projection cannot be completed.
        }

        // Even when this writer cannot supply exact size information, assess older path warnings
        // using the same snapshot that was measured and will be written.
        return (false, AssessPlannedPartLosses(formatId, parts, includeSizes: false, sourceIndex, cancellationToken) ?? []);
    }

    private IReadOnlyList<FileFormatDataLossItem>? AssessPlannedPartLosses(string formatId,
        IReadOnlyList<IReadOnlyList<CatalogEntry>> parts, bool includeSizes,
        IReadOnlyDictionary<string, CatalogDocument> sourceIndex, CancellationToken cancellationToken)
    {
        if (!LegacyPathCaseCollisions.SupportsFormat(formatId))
        {
            return [];
        }

        var collisions = new LegacyPathCaseCollisions();
        var sizeNames = new LegacySizeNameLoss();
        var directorySizes = 0;
        var precisionSizes = 0;
        string? directorySample = null;
        string? precisionSample = null;
        foreach (var part in parts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var documents = ResolveDocuments(part, sourceIndex);
            var rows = CatalogSaveSnapshot.BuildStandaloneRows(formatId, documents, part, sourceIndex);
            collisions.AddPart(rows, formatId, cancellationToken);
            sizeNames.AddPart(rows, formatId, cancellationToken);
            if (!includeSizes)
            {
                continue;
            }

            var projected = LegacyRowPaths.Build(rows,
                omitCatalogLibraryRoot: formatId.Equals("legacy-cscd", StringComparison.OrdinalIgnoreCase),
                textFormat: !formatId.Equals("legacy-scd-binary", StringComparison.OrdinalIgnoreCase));
            foreach (var row in projected)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var source = documents[row.SourceIndex];
                if (row.IsDirectory && source.Size > 0)
                {
                    directorySizes++;
                    directorySample ??= source.Name;
                }

                if (row.SizeBytes is not >= 0)
                {
                    continue;
                }

                var size = LegacyScdSize.Format(row.SizeBytes.Value);
                if (!LegacyScdSize.TryParse(size, out var restoredBytes) || restoredBytes != source.Size)
                {
                    precisionSizes++;
                    precisionSample ??= FormattableString.Invariant($"{source.Name}: {source.Size} bytes → {size.Trim()}");
                }
            }
        }

        var losses = collisions.CreateLossItems().ToList();
        if (sizeNames.CreateLossItem() is { } sizeLoss)
        {
            losses.Add(sizeLoss);
        }

        if (directorySizes > 0)
        {
            losses.Add(new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
                LegacyCatalogLossNames.DirectorySizes, directorySizes, directorySample));
        }

        if (precisionSizes > 0)
        {
            losses.Add(new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
                LegacyCatalogLossNames.SizePrecision, precisionSizes, precisionSample));
        }

        return losses;
    }

    private object BuildPayload(FileFormatManager manager, string formatId, string fileName,
        IReadOnlyList<CatalogDocument> documents,
        IReadOnlyList<CatalogEntry> entries, IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        IReadOnlyDictionary<string, CatalogDocument> sourceIndex)
    {
        var locations = ReadLocations(catalogScopeItems);
        var preserveExactProperties = CatalogSaveService.SupportsExactProperties(manager, formatId, fileName);
        var rows = CatalogSaveSnapshot.BuildStandaloneRows(formatId, documents, entries, sourceIndex, preserveExactProperties);
        return CatalogSaveService.BuildPayload(formatId, rows,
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
        IReadOnlyList<LocationDocument> locations, CatalogDocumentRepository? repository,
        IReadOnlyDictionary<string, CatalogDocument>? sourceIndex, FileFormatManager formats)
        : ReadOnlyCollection<FileFormatDataLossItem>(items)
    {
        public IReadOnlyList<TagDocument> Tags { get; } = tags;
        public IReadOnlyList<LocationDocument> Locations { get; } = locations;
        public CatalogDocumentRepository? Repository { get; } = repository;
        public IReadOnlyDictionary<string, CatalogDocument>? SourceIndex { get; } = sourceIndex;
        public FileFormatManager Formats { get; } = formats;
    }

    private IReadOnlyDictionary<string, CatalogDocument> GetRunSourceIndex(IReadOnlyList<FileFormatDataLossItem> items)
    {
        if (items is not CatalogScopeSnapshot snapshot)
        {
            return GetSourceIndex();
        }

        if (snapshot.SourceIndex is not { } sourceIndex || !ReferenceEquals(snapshot.Repository, openCatalog.Repository))
        {
            throw new CatalogSaveSourceChangedException();
        }

        return sourceIndex;
    }

    private FileFormatManager GetRunFormats(IReadOnlyList<FileFormatDataLossItem> items) =>
        items is CatalogScopeSnapshot snapshot ? snapshot.Formats : formats();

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

        return GetSourceIndex(repository);
    }

    private IReadOnlyDictionary<string, CatalogDocument> GetSourceIndex(CatalogDocumentRepository repository)
    {
        return snapshotIndexes.GetValue(repository.GetAll(), static snapshot =>
            snapshot.ToDictionary(static document => document.Id, StringComparer.Ordinal));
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

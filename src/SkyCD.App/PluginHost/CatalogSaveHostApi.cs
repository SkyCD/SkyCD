using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.FileFormats;
using System.Reflection;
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

    private async Task<IReadOnlyList<FileFormatDataLossItem>> AssessDocumentLossAsync(string formatId, string fileName,
        IReadOnlyList<CatalogDocument> documents, CatalogScopeSnapshot scope, CancellationToken cancellationToken)
    {
        var manager = scope.Formats;
        var preserveExactProperties = CatalogWritePreparation.SupportsExactProperties(manager, formatId, fileName);
        var records = documents.Select(document => CatalogRecordProjection.Read(document));
        var reportedLoss = await manager.AssessDataLossAsync(formatId, fileName, records.ToAsyncEnumerable(),
            CatalogWritePreparation.GetLossScopeItems(formatId, scope, scope.Tags, scope.Locations),
            cancellationToken).ConfigureAwait(false);
        var ascdFallback = LegacyAscdPropertyLoss.Assess(formatId, documents).Where(fallback =>
            !reportedLoss.Any(item => item.Category == fallback.Category &&
                item.Name.Equals(fallback.Name, StringComparison.OrdinalIgnoreCase)));
        return [.. reportedLoss, .. ascdFallback, .. CatalogPropertyCollisionLoss.Assess(documents, preserveExactProperties)];
    }

    private (bool HasExactSizes, IReadOnlyList<FileFormatDataLossItem> Losses)? AssessPlannedPartLossesWithExactSizes(string formatId,
        IReadOnlyList<IReadOnlyList<CatalogEntry>> parts, CatalogScopeSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        if (!LegacyPathCaseCollisions.SupportsFormat(formatId))
        {
            return null;
        }

        var sourceIndex = snapshot.SourceIndex;
        try
        {
            var provider = snapshot.Formats.GetWriterForFormat(formatId);
            var providerType = provider.GetType();
            // Match both the current writer and older installations that still bundle CSCD with SCD.
            var assemblyName = providerType.Assembly.GetName().Name;
            var expectedType = (formatId.ToLowerInvariant(), assemblyName) switch
            {
                ("legacy-scd", "SkyCD.Plugin.FileFormat.LegacySkyCD") => "LegacyScdPlugin",
                ("legacy-scd-binary", "SkyCD.Plugin.FileFormat.LegacySkyCD") => "LegacyScdBinaryPlugin",
                ("legacy-cscd", "SkyCD.Plugin.FileFormat.CompressedTextSkyCD" or "SkyCD.Plugin.FileFormat.LegacySkyCD") => "LegacyCscdPlugin",
                _ => null
            };
            if (expectedType is not null && providerType.FullName == $"{assemblyName}.{expectedType}" &&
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
                FileFormatDataLossFields.LegacyDirectorySizes, directorySizes, directorySample));
        }

        if (precisionSizes > 0)
        {
            losses.Add(new FileFormatDataLossItem(FileFormatDataLossCategories.Entries,
                FileFormatDataLossFields.SizePrecision, precisionSizes, precisionSample));
        }

        return losses;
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

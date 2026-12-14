using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.FileFormats;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Locations;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Presentation.Catalog;

internal static class CatalogWritePreparation
{
    internal static List<Dictionary<string, object?>> BuildRows(
        IReadOnlyList<CatalogDocument> documents, bool preserveExactProperties, bool forExport)
    {
        var rows = CatalogSaveSnapshot.BuildRows(documents, preserveExactProperties: preserveExactProperties);
        if (forExport)
        {
            foreach (var row in rows)
            {
                if (row["properties"] is Dictionary<string, object?> properties &&
                    properties.TryGetValue(KnownPropertyKeys.LastWriteTime, out var modified) && modified is not null)
                {
                    row["modified"] = modified;
                }
            }
        }

        return rows;
    }

    internal static async Task<IReadOnlyList<FileFormatDataLossItem>> AssessAsync(
        FileFormatManager formats, string formatId, string path, IReadOnlyList<CatalogDocument> documents,
        List<Dictionary<string, object?>> rows, IReadOnlyList<FileFormatDataLossItem> lossScopeItems,
        IReadOnlyList<FileFormatDataLossItem> collisionLoss, CancellationToken cancellationToken)
    {
        var records = documents.Select((document, index) => CatalogRecordProjection.Read(document) with
        {
            Path = rows[index].GetValueOrDefault("path") as string
        });
        var reportedLoss = await formats.AssessDataLossAsync(formatId, Path.GetFileName(path),
            records.ToAsyncEnumerable(), lossScopeItems, cancellationToken).ConfigureAwait(false);
        var loss = reportedLoss.Concat(collisionLoss).ToList();
        var legacyLoss = new List<FileFormatDataLossItem>();
        if (LegacyPathCaseCollisions.SupportsFormat(formatId))
        {
            var caseCollisions = new LegacyPathCaseCollisions();
            caseCollisions.AddPart(rows, formatId, cancellationToken);
            legacyLoss.AddRange(caseCollisions.CreateLossItems());
            var sizeNames = new LegacySizeNameLoss();
            sizeNames.AddPart(rows, formatId, cancellationToken);
            if (sizeNames.CreateLossItem() is { } sizeLoss)
            {
                legacyLoss.Add(sizeLoss);
            }
        }

        // Older installed writers rely on the host's assessment. Use their fallback only
        // for diagnostics that the selected writer did not already report.
        loss.AddRange(legacyLoss.Where(fallback => !reportedLoss.Any(item =>
            item.Category == fallback.Category && item.Name.Equals(fallback.Name, StringComparison.OrdinalIgnoreCase))));
        return loss;
    }

    internal static IReadOnlyList<FileFormatDataLossItem> GetLossScopeItems(
        IFileWriter writer, IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        IReadOnlyList<TagDocument>? tagDefinitions, IReadOnlyList<LocationDocument>? locationDefinitions = null)
    {
        var metadata = BuildMetadata(writer, tagDefinitions, locationDefinitions);
        var preparation = writer as IFileWriterPreparation;
        return catalogScopeItems.Where(item =>
            preparation?.HandlesCatalogScopeLoss(item) != true &&
            !(item.Category == CatalogScopeDataService.TagDefinitionsCategory &&
                item.Name == CatalogScopeDataService.TagDefinitionsName && metadata.ContainsKey(item.Name)) &&
            !(item.Category == CatalogScopeDataService.LocationDefinitionsCategory &&
                item.Name == CatalogScopeDataService.LocationDefinitionsName && metadata.ContainsKey(item.Name))).ToArray();
    }

    private static Dictionary<string, object?> BuildMetadata(IFileWriter writer,
        IReadOnlyList<TagDocument>? tagDefinitions, IReadOnlyList<LocationDocument>? locationDefinitions)
    {
        var metadata = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (tagDefinitions is { Count: > 0 } && SupportsMetadata(writer, CatalogScopeDataService.TagDefinitionsName))
        {
            metadata[CatalogScopeDataService.TagDefinitionsName] = tagDefinitions.Select(static tag => new { tag.Id, tag.Name }).ToArray();
        }

        if (locationDefinitions is not null && SupportsMetadata(writer, CatalogScopeDataService.LocationDefinitionsName))
        {
            metadata[CatalogScopeDataService.LocationDefinitionsName] = locationDefinitions;
        }

        return metadata;
    }

    private static bool SupportsMetadata(IFileWriter writer, string name) =>
        writer is IFileWriterPreparation preparation ? preparation.SupportsCatalogMetadata(name) : IsNativeJson(writer);

    internal static CatalogFileOutput BuildOutput(IFileWriter writer,
        IReadOnlyList<CatalogDocument> documents, List<Dictionary<string, object?>> rows,
        IReadOnlyList<TagDocument>? tagDefinitions, IReadOnlyList<LocationDocument>? locationDefinitions)
    {
        var locationsById = locationDefinitions?.ToDictionary(static location => location.Id, StringComparer.Ordinal);
        var records = documents.Select((document, index) =>
        {
            var row = rows[index];
            var properties = (Dictionary<string, object?>)row["properties"]!;
            if (CatalogLocationService.TryReadDirectLocationId(document, out var id))
            {
                var location = locationsById?.GetValueOrDefault(id);
                properties = new Dictionary<string, object?>(properties, StringComparer.Ordinal)
                {
                    [KnownPropertyKeys.ItemLocation] = location is not null
                        ? CatalogLocationService.ToItemLocation(location)
                        : (document.Properties.GetValueOrDefault(KnownPropertyKeys.ItemLocation) as ItemLocation) ?? new ItemLocation { SourceId = id }
                };
                properties.Remove(CatalogLocationService.LegacyLocationPropertyKey);
            }

            return CatalogRecordProjection.Project(document, properties) with
            {
                Path = row.GetValueOrDefault("path") as string,
                ParentId = row["parentId"] as string,
                ChildrenCount = (long)row["childrenCount"]!
            };
        });
        var metadata = BuildMetadata(writer, tagDefinitions, locationDefinitions);
        return new CatalogFileOutput(records, metadata.Count == 0 ? null : metadata);
    }

    internal static bool SupportsExactProperties(FileFormatManager manager, string formatId, string? fileName)
    {
        var writer = manager.GetWriterForFormat(formatId, fileName);
        if (writer is IFileWriterPreparation preparation)
        {
            return preparation.SupportsExactPropertyNames;
        }

        const string jsonAssembly = "SkyCD.Plugin.FileFormat.Json.Export";
        var writerType = writer.GetType();
        return IsNativeJson(writer) && writerType.FullName == jsonAssembly + ".JsonCatalogPlugin" &&
            writerType.Assembly.GetName().Name == jsonAssembly &&
            writerType.GetProperty("ExactPropertyNamesVersion")?.GetValue(writer) is 1;
    }

    private static bool IsNativeJson(IFileWriter writer) =>
        string.Equals(writer.SupportedFormat.FormatId, "skycd-json", StringComparison.OrdinalIgnoreCase);
}

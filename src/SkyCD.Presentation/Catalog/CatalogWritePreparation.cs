using KnownPropertyKeys = SkyCD.SDK.Capabilities.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.FileFormats;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Parsing;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Locations;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Presentation.Catalog;

internal static class CatalogWritePreparation
{
    internal static List<Dictionary<string, object?>> BuildRows(
        string formatId, IReadOnlyList<CatalogDocument> documents, bool preserveExactProperties, bool forExport)
    {
        var rows = CatalogSaveSnapshot.BuildRows(documents, preserveExactProperties: preserveExactProperties,
            includeUnresolvedAscdStatuses: IsAscd(formatId));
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
        var records = documents.Select(document => CatalogRecordProjection.Read(document));
        var reportedLoss = await formats.AssessDataLossAsync(formatId, Path.GetFileName(path),
            records.ToAsyncEnumerable(), lossScopeItems, cancellationToken).ConfigureAwait(false);
        var loss = reportedLoss
            .Concat(LegacyAscdPropertyLoss.Assess(formatId, documents))
            .Concat(collisionLoss).ToList();
        if (LegacyPathCaseCollisions.SupportsFormat(formatId))
        {
            var caseCollisions = new LegacyPathCaseCollisions();
            caseCollisions.AddPart(rows, formatId, cancellationToken);
            loss.AddRange(caseCollisions.CreateLossItems());
            var sizeNames = new LegacySizeNameLoss();
            sizeNames.AddPart(rows, formatId, cancellationToken);
            if (sizeNames.CreateLossItem() is { } sizeLoss)
            {
                loss.Add(sizeLoss);
            }
        }

        return loss;
    }

    internal static IReadOnlyList<FileFormatDataLossItem> GetLossScopeItems(
        string formatId, IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        IReadOnlyList<TagDocument>? tagDefinitions, IReadOnlyList<LocationDocument>? locationDefinitions = null)
    {
        if (IsAscd(formatId))
        {
            catalogScopeItems = catalogScopeItems.Where(item => item.Category != FileFormatDataLossCategories.Statuses ||
                item.Name != "statusDefinitions").ToArray();
        }

        if (!IsNativeJson(formatId) && !IsAscd(formatId))
        {
            return catalogScopeItems;
        }

        return catalogScopeItems.Where(item =>
            !(tagDefinitions is { Count: > 0 } && item.Category == CatalogScopeDataService.TagDefinitionsCategory &&
                item.Name == CatalogScopeDataService.TagDefinitionsName) &&
            !(locationDefinitions is not null && item.Category == CatalogScopeDataService.LocationDefinitionsCategory &&
                item.Name == CatalogScopeDataService.LocationDefinitionsName)).ToArray();
    }

    internal static bool IsAscd(string formatId) => formatId.Equals("legacy-ascd", StringComparison.OrdinalIgnoreCase);

    internal static object BuildPayload(string formatId, List<Dictionary<string, object?>> rows,
        IReadOnlyList<TagDocument>? tagDefinitions, IReadOnlyList<LocationDocument>? locationDefinitions = null)
    {
        // Validate the exceptional URL segment before the provider converts typed errors
        // into text. This also covers byte-cap measurement and saves without confirmation.
        if (LegacyPathCaseCollisions.SupportsFormat(formatId) &&
            rows.Any(row => row["name"] is "." or ".."))
        {
            LegacyRowPaths.Build(rows,
                omitCatalogLibraryRoot: formatId.Equals("legacy-cscd", StringComparison.OrdinalIgnoreCase),
                textFormat: !formatId.Equals("legacy-scd-binary", StringComparison.OrdinalIgnoreCase));
        }

        var preparedRows = LegacyAscdPropertyLoss.PrepareRows(formatId, rows);
        if ((!IsNativeJson(formatId) && !IsAscd(formatId)) ||
            (tagDefinitions is not { Count: > 0 } && locationDefinitions is null))
        {
            return preparedRows;
        }

        var payload = new Dictionary<string, object?> { ["nodes"] = preparedRows };
        if (tagDefinitions is { Count: > 0 })
        {
            payload["tagDefinitions"] = tagDefinitions.Select(static tag => new { tag.Id, tag.Name }).ToArray();
        }

        if (locationDefinitions is not null)
        {
            payload[CatalogScopeDataService.LocationDefinitionsName] = locationDefinitions;
        }

        return payload;
    }

    internal static CatalogFileOutput BuildOutput(string formatId,
        IReadOnlyList<CatalogDocument> documents, List<Dictionary<string, object?>> rows,
        IReadOnlyList<TagDocument>? tagDefinitions, IReadOnlyList<LocationDocument>? locationDefinitions)
    {
        var payload = BuildPayload(formatId, rows, tagDefinitions, locationDefinitions);
        var locationsById = locationDefinitions?.ToDictionary(static location => location.Id, StringComparer.Ordinal);
        var records = documents.Select((document, index) =>
        {
            var row = rows[index];
            var properties = (Dictionary<string, object?>)row["properties"]!;
            if (locationsById is not null &&
                properties.GetValueOrDefault(CatalogLocationService.LocationPropertyKey) is string id &&
                locationsById.TryGetValue(id, out var location))
            {
                properties = new Dictionary<string, object?>(properties, StringComparer.Ordinal)
                {
                    [KnownPropertyKeys.ItemLocation] = new ItemLocation
                    {
                        SourceId = location.Id,
                        Name = location.Name,
                        IsGeographic = location.IsGeographic,
                        Address = location.Address,
                        CountryCode = location.CountryCode,
                        City = location.City,
                        Floor = location.Floor,
                        Unit = location.Unit,
                        Latitude = location.Latitude,
                        Longitude = location.Longitude
                    }
                };
                properties.Remove(CatalogLocationService.LocationPropertyKey);
            }

            return CatalogRecordProjection.Project(document, properties) with
            {
                Path = row.GetValueOrDefault("path") as string,
                ParentId = row["parentId"] as string,
                ChildrenCount = (long)row["childrenCount"]!
            };
        });
        var sections = payload is IReadOnlyDictionary<string, object?> fields
            ? fields.Where(field => !string.Equals(field.Key, "nodes", StringComparison.Ordinal))
                .ToDictionary(field => field.Key, field => field.Value, StringComparer.Ordinal)
            : null;

        return new CatalogFileOutput(records, sections);
    }

    internal static bool SupportsExactProperties(FileFormatManager manager, string formatId, string? fileName)
    {
        var expectedType = formatId.ToLowerInvariant() switch
        {
            "skycd-json" => "SkyCD.Plugin.FileFormat.Json.Export.JsonCatalogPlugin",
            "legacy-ascd" => "SkyCD.Plugin.FileFormat.NativeSkyCD.NativeAscdPlugin",
            _ => null
        };
        if (expectedType is null)
        {
            return false;
        }

        var writer = manager.GetWriterForFormat(formatId, fileName);
        var writerType = writer.GetType();
        var expectedAssembly = expectedType[..expectedType.LastIndexOf('.')];
        return writerType.FullName == expectedType && writerType.Assembly.GetName().Name == expectedAssembly &&
            writerType.GetProperty("ExactPropertyNamesVersion")?.GetValue(writer) is 1;
    }

    private static bool IsNativeJson(string formatId) =>
        string.Equals(formatId, "skycd-json", StringComparison.OrdinalIgnoreCase);
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.FileFormats;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Presentation.Catalog;

using SkyCD.Plugin.FileFormat.LegacySkyCD.Parsing;

namespace SkyCD.App;

/// <summary>
/// What a save would lose in the routed format, used to drive the confirmation dialog.
/// </summary>
public sealed record CatalogSavePreview(string FormatDisplayName, IReadOnlyList<FileFormatDataLossItem> Items);

public sealed class CatalogSaveService(FileFormatManager formats)
{
    /// <summary>
    /// Assesses loss for the target path, asks for confirmation when anything would be lost, and only
    /// then writes. Declining leaves the target file untouched.
    /// </summary>
    public async Task<bool> SaveAsync(
        string path,
        IReadOnlyList<CatalogDocument> documents,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        Func<CatalogSavePreview, Task<bool>>? confirmLoss,
        CancellationToken cancellationToken = default,
        bool retryElevatedOnAccessDenied = false,
        string? selectedFormatId = null,
        IReadOnlyList<TagDocument>? tagDefinitions = null,
        IReadOnlyList<LocationDocument>? locationDefinitions = null) =>
        await SaveWithFormatAsync(path, documents, catalogScopeItems, confirmLoss, cancellationToken,
            retryElevatedOnAccessDenied, selectedFormatId, tagDefinitions, locationDefinitions) is not null;

    internal async Task<string?> SaveWithFormatAsync(
        string path,
        IReadOnlyList<CatalogDocument> documents,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        Func<CatalogSavePreview, Task<bool>>? confirmLoss,
        CancellationToken cancellationToken = default,
        bool retryElevatedOnAccessDenied = false,
        string? selectedFormatId = null,
        IReadOnlyList<TagDocument>? tagDefinitions = null,
        IReadOnlyList<LocationDocument>? locationDefinitions = null)
    {
        var formatId = formats.ResolveCatalogSaveFormatId(path, selectedFormatId);
        // Assess the original property keys before building the collapsed write rows.
        var preserveExactProperties = SupportsExactProperties(formats, formatId, path);
        var collisionLoss = CatalogPropertyCollisionLoss.Assess(documents, preserveExactProperties);
        if (confirmLoss is null && collisionLoss.Count > 0)
        {
            return null;
        }

        var rows = CatalogSaveSnapshot.BuildRows(documents, preserveExactProperties: preserveExactProperties,
            includeUnresolvedAscdStatuses: IsAscd(formatId));

        if (confirmLoss is not null)
        {
            var entries = CatalogSaveSnapshot.BuildEntries(documents);
            var lossScopeItems = GetLossScopeItems(formatId, catalogScopeItems, tagDefinitions, locationDefinitions);
            var loss = formats.AssessDataLoss(formatId, System.IO.Path.GetFileName(path), entries, lossScopeItems)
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

            if (loss.Count > 0)
            {
                var displayName = formats.GetSaveFormats()
                    .FirstOrDefault(format => format.FormatId.Equals(formatId, StringComparison.OrdinalIgnoreCase))
                    ?.DisplayName ?? formatId;
                if (!await confirmLoss(new CatalogSavePreview(displayName, loss)))
                {
                    return null;
                }
            }
        }

        var payload = BuildPayload(formatId, rows, tagDefinitions, locationDefinitions);
        await WriteWithElevatedRetryAsync(formatId, path, payload, catalogScopeItems, cancellationToken,
            retryElevatedOnAccessDenied && ElevatedCatalogSave.IsSupported ? ElevatedCatalogSave.CommitAsync : null);
        return formatId;
    }

    private async Task WriteWithElevatedRetryAsync(
        string formatId, string path, object payload,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems, CancellationToken cancellationToken,
        Func<string, string, Task<bool>>? commitElevated, bool allowInPlaceFallback = true)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var destination = Path.GetFullPath(path);
        try
        {
            await formats.WriteFileAsync(formatId, destination, payload, overwrite: true, preserveInputOrder: false,
                cancellationToken: cancellationToken, catalogScopeItems: catalogScopeItems,
                allowInPlaceFallback: allowInPlaceFallback);
        }
        catch (CatalogSaveIOException destinationError) when (commitElevated is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? stagedFile = null;
            try
            {
                // Keep plugin serialization in the current process. The elevated process only commits the bytes.
                await using (var stream = ElevatedCatalogSave.OpenStagingFile(Path.GetTempPath()))
                {
                    stagedFile = stream.Name;
                    await formats.WriteAsync(new FileFormatWriteRequest
                    {
                        FormatId = formatId,
                        FileName = Path.GetFileName(destination),
                        Target = stream,
                        Payload = payload,
                        CatalogScopeItems = catalogScopeItems
                    }, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (!await commitElevated(stagedFile, destination))
                {
                    throw;
                }
            }
            catch (CatalogSaveStagingException stagingError)
            {
                throw new CatalogSaveStagingException(stagingError.DirectoryPath, stagingError, destinationError);
            }
            finally
            {
                if (stagedFile is not null) ElevatedCatalogSave.DeleteTemporaryFile(stagedFile);
            }
        }
    }

    public Task ExportAsync(
        string path,
        string? selectedFormatId,
        IReadOnlyList<CatalogDocument> documents,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        CancellationToken cancellationToken = default,
        IReadOnlyList<TagDocument>? tagDefinitions = null,
        IReadOnlyList<LocationDocument>? locationDefinitions = null) =>
        ExportWithElevatedRetryAsync(path, selectedFormatId, documents, catalogScopeItems, null, cancellationToken,
            tagDefinitions, locationDefinitions);

    internal Task ExportWithElevatedRetryAsync(
        string path,
        string? selectedFormatId,
        IReadOnlyList<CatalogDocument> documents,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        Func<string, string, Task<bool>>? commitElevated,
        CancellationToken cancellationToken = default,
        IReadOnlyList<TagDocument>? tagDefinitions = null,
        IReadOnlyList<LocationDocument>? locationDefinitions = null)
    {
        var formatId = formats.ResolveExportFormatId(path, selectedFormatId);
        var rows = CatalogSaveSnapshot.BuildRows(documents,
            preserveExactProperties: SupportsExactProperties(formats, formatId, path),
            includeUnresolvedAscdStatuses: IsAscd(formatId));
        foreach (var row in rows)
        {
            if (row["properties"] is Dictionary<string, object?> properties
                && properties.TryGetValue("LastWriteTime", out var modified) && modified is not null)
            {
                row["modified"] = modified;
            }
        }

        var payload = BuildPayload(formatId, rows, tagDefinitions, locationDefinitions);
        return WriteWithElevatedRetryAsync(formatId, path, payload, catalogScopeItems, cancellationToken,
            commitElevated, allowInPlaceFallback: false);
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

    private static bool IsAscd(string formatId) => formatId.Equals("legacy-ascd", StringComparison.OrdinalIgnoreCase);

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

    internal static bool SupportsExactProperties(FileFormatManager manager, string formatId, string? fileName)
    {
        var expectedType = formatId.ToLowerInvariant() switch
        {
            "skycd-json" => "SkyCD.Plugin.FileFormat.Json.JsonCatalogPlugin",
            "legacy-ascd" => "SkyCD.Plugin.FileFormat.LegacySkyCD.LegacyAscdPlugin",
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

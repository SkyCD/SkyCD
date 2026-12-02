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
        IReadOnlyList<TagDocument>? tagDefinitions = null) =>
        await SaveWithFormatAsync(path, documents, catalogScopeItems, confirmLoss, cancellationToken,
            retryElevatedOnAccessDenied, selectedFormatId, tagDefinitions) is not null;

    internal async Task<string?> SaveWithFormatAsync(
        string path,
        IReadOnlyList<CatalogDocument> documents,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        Func<CatalogSavePreview, Task<bool>>? confirmLoss,
        CancellationToken cancellationToken = default,
        bool retryElevatedOnAccessDenied = false,
        string? selectedFormatId = null,
        IReadOnlyList<TagDocument>? tagDefinitions = null)
    {
        var formatId = formats.ResolveCatalogSaveFormatId(path, selectedFormatId);
        var rows = CatalogSaveSnapshot.BuildRows(documents);
        if (confirmLoss is not null)
        {
            var entries = CatalogSaveSnapshot.BuildEntries(documents);
            var lossScopeItems = GetLossScopeItems(formatId, catalogScopeItems, tagDefinitions);
            var loss = formats.AssessDataLoss(formatId, System.IO.Path.GetFileName(path), entries, lossScopeItems).ToList();
            if (LegacyPathCaseCollisions.SupportsFormat(formatId))
            {
                var caseCollisions = new LegacyPathCaseCollisions();
                caseCollisions.AddPart(rows, formatId, cancellationToken);
                if (caseCollisions.CreateLossItem() is { } caseLoss)
                {
                    loss.Add(caseLoss);
                }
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

        try
        {
            var payload = BuildPayload(formatId, rows, tagDefinitions);
            await formats.WriteFileAsync(formatId, path, payload, cancellationToken: cancellationToken,
                catalogScopeItems: catalogScopeItems);
        }
        catch (CatalogSaveIOException) when (retryElevatedOnAccessDenied && ElevatedCatalogSave.IsSupported)
        {
            var destination = Path.GetFullPath(path);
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
                        Payload = BuildPayload(formatId, rows, tagDefinitions),
                        CatalogScopeItems = catalogScopeItems
                    }, cancellationToken);
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (!await ElevatedCatalogSave.CommitAsync(stagedFile, destination))
                {
                    throw;
                }
            }
            finally
            {
                if (stagedFile is not null) ElevatedCatalogSave.DeleteTemporaryFile(stagedFile);
            }
        }

        return formatId;
    }

    public Task ExportAsync(
        string path,
        string? selectedFormatId,
        IReadOnlyList<CatalogDocument> documents,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        CancellationToken cancellationToken = default)
    {
        var formatId = formats.ResolveExportFormatId(path, selectedFormatId);
        var rows = CatalogSaveSnapshot.BuildRows(documents);
        foreach (var row in rows)
        {
            if (row["properties"] is Dictionary<string, object?> properties
                && properties.TryGetValue("LastWriteTime", out var modified) && modified is not null)
            {
                row["modified"] = modified;
            }
        }

        return formats.WriteFileAsync(formatId, path, rows, cancellationToken: cancellationToken,
            catalogScopeItems: catalogScopeItems);
    }

    internal static IReadOnlyList<FileFormatDataLossItem> GetLossScopeItems(
        string formatId, IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        IReadOnlyList<TagDocument>? tagDefinitions) =>
        WritesTagDefinitions(formatId, tagDefinitions)
            ? catalogScopeItems.Where(static item => item.Category != CatalogScopeDataService.TagDefinitionsCategory ||
                item.Name != CatalogScopeDataService.TagDefinitionsName).ToArray()
            : catalogScopeItems;

    internal static object BuildPayload(string formatId, List<Dictionary<string, object?>> rows,
        IReadOnlyList<TagDocument>? tagDefinitions)
    {
        if (!WritesTagDefinitions(formatId, tagDefinitions))
        {
            return rows;
        }

        return new Dictionary<string, object?>
        {
            ["nodes"] = rows,
            ["tagDefinitions"] = tagDefinitions!.Select(static tag => new Dictionary<string, object?>
            {
                ["id"] = tag.Id,
                ["name"] = tag.Name
            }).ToArray()
        };
    }

    private static bool WritesTagDefinitions(string formatId, IReadOnlyList<TagDocument>? tagDefinitions) =>
        tagDefinitions is { Count: > 0 } && string.Equals(formatId, "skycd-json", StringComparison.OrdinalIgnoreCase);
}

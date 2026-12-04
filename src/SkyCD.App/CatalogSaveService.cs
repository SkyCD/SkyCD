using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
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
        var preserveExactProperties = CatalogWritePreparation.SupportsExactProperties(formats, formatId, path);
        var collisionLoss = CatalogPropertyCollisionLoss.Assess(documents, preserveExactProperties);
        if (confirmLoss is null && collisionLoss.Count > 0)
        {
            return null;
        }

        var rows = CatalogWritePreparation.BuildRows(formatId, documents, preserveExactProperties, forExport: false);

        if (confirmLoss is not null)
        {
            var lossScopeItems = CatalogWritePreparation.GetLossScopeItems(formatId, catalogScopeItems,
                tagDefinitions, locationDefinitions);
            var loss = CatalogWritePreparation.Assess(formats, formatId, path, documents, rows, lossScopeItems,
                collisionLoss, cancellationToken);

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

        var payload = CatalogWritePreparation.BuildPayload(formatId, rows, tagDefinitions, locationDefinitions);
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
        var rows = CatalogWritePreparation.BuildRows(formatId, documents,
            CatalogWritePreparation.SupportsExactProperties(formats, formatId, path), forExport: true);
        var payload = CatalogWritePreparation.BuildPayload(formatId, rows, tagDefinitions, locationDefinitions);
        return WriteWithElevatedRetryAsync(formatId, path, payload, catalogScopeItems, cancellationToken,
            commitElevated, allowInPlaceFallback: false);
    }
}

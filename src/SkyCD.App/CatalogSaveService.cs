using SkyCD.SDK.Capabilities.Catalog;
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
        IReadOnlyList<LocationDocument>? locationDefinitions = null,
        CatalogFormatMetadata? sourceMetadata = null)
    {
        var formatId = formats.ResolveCatalogSaveFormatId(path, selectedFormatId);
        var writer = formats.GetWriterForFormat(formatId, Path.GetFileName(path));
        // Assess the original property keys before building the collapsed write rows.
        var preserveExactProperties = CatalogWritePreparation.SupportsExactProperties(formats, formatId, path);
        var collisionLoss = CatalogPropertyCollisionLoss.Assess(documents, preserveExactProperties);
        if (confirmLoss is null && (collisionLoss.Count > 0 || sourceMetadata?.GetLoss(formatId).Count > 0))
        {
            return null;
        }

        var rows = CatalogWritePreparation.BuildRows(documents, preserveExactProperties, forExport: false);

        if (confirmLoss is not null)
        {
            var lossScopeItems = CatalogWritePreparation.GetLossScopeItems(writer, catalogScopeItems,
                tagDefinitions, locationDefinitions);
            var loss = await CatalogWritePreparation.AssessAsync(formats, formatId, path, documents, rows, lossScopeItems,
                collisionLoss, cancellationToken);
            loss = loss.Concat(sourceMetadata?.GetLoss(formatId) ?? []).ToArray();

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

        var payload = CatalogWritePreparation.BuildOutput(writer, documents, rows, tagDefinitions, locationDefinitions);
        if (sourceMetadata is not null)
            payload = payload with { Metadata = sourceMetadata.Merge(formatId, payload.Metadata) };
        await WriteWithElevatedRetryAsync(formatId, path, payload, cancellationToken,
            retryElevatedOnAccessDenied && ElevatedCatalogSave.IsSupported ? ElevatedCatalogSave.CommitAsync : null);
        return formatId;
    }

    private async Task WriteWithElevatedRetryAsync(
        string formatId, string path, CatalogFileOutput payload, CancellationToken cancellationToken,
        Func<string, string, Task<bool>>? commitElevated, bool allowInPlaceFallback = true)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var destination = Path.GetFullPath(path);
        var fileName = Path.GetFileName(destination);
        IAsyncEnumerable<CatalogRecord> PrepareRecords() =>
            formats.PrepareRecordsForWrite(formatId, fileName, payload.Records.ToAsyncEnumerable(), cancellationToken);

        try
        {
            await formats.WriteCatalogFileAsync(formatId, destination, PrepareRecords(),
                payload.Metadata, cancellationToken: cancellationToken, allowInPlaceFallback: allowInPlaceFallback);
        }
        catch (CatalogSaveIOException destinationError) when (commitElevated is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var staging = Directory.CreateTempSubdirectory("skycd-elevate-");
            var stagedFile = Path.Combine(staging.FullName, Path.GetFileName(destination));
            try
            {
                // Keep serialization in this process. The elevated process only commits the bytes.
                await formats.WriteCatalogAsync(formatId, stagedFile, PrepareRecords(),
                    payload.Metadata, cancellationToken);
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
                ElevatedCatalogSave.DeleteTemporaryFile(stagedFile);
                try { staging.Delete(); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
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

    internal async Task<string?> ExportWithElevatedRetryAsync(
        string path,
        string? selectedFormatId,
        IReadOnlyList<CatalogDocument> documents,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        Func<string, string, Task<bool>>? commitElevated,
        CancellationToken cancellationToken = default,
        IReadOnlyList<TagDocument>? tagDefinitions = null,
        IReadOnlyList<LocationDocument>? locationDefinitions = null,
        CatalogFormatMetadata? sourceMetadata = null,
        Func<CatalogSavePreview, Task<bool>>? confirmLoss = null)
    {
        var formatId = formats.ResolveExportFormatId(path, selectedFormatId);
        var writer = formats.GetWriterForFormat(formatId, Path.GetFileName(path));
        var metadataLoss = sourceMetadata?.GetLoss(formatId) ?? [];
        if (metadataLoss.Count > 0)
        {
            var displayName = formats.GetExportFormats()
                .FirstOrDefault(format => format.FormatId.Equals(formatId, StringComparison.OrdinalIgnoreCase))
                ?.DisplayName ?? formatId;
            if (confirmLoss is null || !await confirmLoss(new CatalogSavePreview(displayName, metadataLoss)))
                return null;
        }
        var rows = CatalogWritePreparation.BuildRows(documents,
            CatalogWritePreparation.SupportsExactProperties(formats, formatId, path), forExport: true);
        var payload = CatalogWritePreparation.BuildOutput(writer, documents, rows, tagDefinitions, locationDefinitions);
        if (sourceMetadata is not null)
            payload = payload with { Metadata = sourceMetadata.Merge(formatId, payload.Metadata) };
        await WriteWithElevatedRetryAsync(formatId, path, payload, cancellationToken,
            commitElevated, allowInPlaceFallback: false);
        return formatId;
    }
}

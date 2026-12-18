using SkyCD.App.Exceptions;
using SkyCD.Core.Catalog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.App.Localization;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Services;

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
        if (confirmLoss is null)
        {
            if (sourceMetadata?.GetLoss(formatId).Count > 0)
            {
                return null;
            }

            var records = new CatalogRecordCollection(documents.Select(document =>
                CatalogRecordProjection.Read(document, serializeTypedProperties: true)));
            var scopeItems = CatalogWritePreparation.AddMalformedTypedPropertyLoss(catalogScopeItems, documents);
            var reportedLoss = await formats.AssessDataLossAsync(formatId, Path.GetFileName(path), records, scopeItems,
                cancellationToken);
            if (CatalogDataLossText.HasCompatibilityAdvisory(reportedLoss))
            {
                return null;
            }
        }

        var rows = CatalogWritePreparation.BuildRows(documents, forExport: false);

        if (confirmLoss is not null)
        {
            var loss = await CatalogWritePreparation.AssessAsync(formats, formatId, path, documents, rows, catalogScopeItems,
                cancellationToken);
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

        var payload = CatalogWritePreparation.BuildOutput(documents, rows, tagDefinitions, locationDefinitions);
        if (sourceMetadata is not null)
            payload = payload with { Metadata = sourceMetadata.Merge(formatId, payload.Metadata) };
        await WriteWithElevatedRetryAsync(formatId, path, new CatalogRecordCollection(payload.Records), payload.Metadata, cancellationToken,
            retryElevatedOnAccessDenied && ElevatedCatalogSave.IsSupported ? ElevatedCatalogSave.CommitAsync : null);
        return formatId;
    }

    private async Task WriteWithElevatedRetryAsync(
        string formatId, string path, ICatalogReadRepository catalog, IReadOnlyDictionary<string, object?>? metadata,
        CancellationToken cancellationToken, Func<string, string, Task<bool>>? commitElevated,
        bool allowInPlaceFallback = true, Action? verifySource = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var destination = Path.GetFullPath(path);
        try
        {
            await formats.WriteCatalogFileAsync(formatId, destination, catalog,
                metadata, cancellationToken: cancellationToken, allowInPlaceFallback: allowInPlaceFallback, verifySource: verifySource);
        }
        catch (CatalogSaveIOException destinationError) when (commitElevated is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DirectoryInfo staging;
            try
            {
                staging = Directory.CreateTempSubdirectory("skycd-elevate-");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new CatalogSaveStagingException(Path.GetTempPath(), exception, destinationError);
            }

            var stagedFile = Path.Combine(staging.FullName, Path.GetFileName(destination));
            try
            {
                // Keep serialization in this process. The elevated process only commits the bytes.
                await formats.WriteCatalogAsync(formatId, stagedFile, catalog, metadata, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                verifySource?.Invoke();
                if (!await commitElevated(stagedFile, destination))
                {
                    throw;
                }
            }
            finally
            {
                try { staging.Delete(recursive: true); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    internal async Task<string?> SaveRepositoryAsync(string path, string? selectedFormatId, CatalogWriteSource source,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems, Func<CatalogSavePreview, Task<bool>>? confirmLoss,
        Func<string, string, Task<bool>>? commitElevated, bool forExport,
        CatalogFormatMetadata? sourceMetadata = null, CancellationToken cancellationToken = default)
    {
        var formatId = forExport ? formats.ResolveExportFormatId(path, selectedFormatId) :
            formats.ResolveCatalogSaveFormatId(path, selectedFormatId);
        var metadataLoss = sourceMetadata?.GetLoss(formatId) ?? [];
        if (confirmLoss is null && metadataLoss.Count > 0) return null;

        if (confirmLoss is not null || !forExport)
        {
            var scopeItems = source.TypedPropertyLoss.Count == 0
                ? catalogScopeItems
                : catalogScopeItems.Concat(source.TypedPropertyLoss).ToArray();
            var loss = await formats.AssessDataLossAsync(formatId, Path.GetFileName(path), source.Assessment,
                scopeItems, cancellationToken, requireSuccessfulAssessment: true);
            loss = loss.Concat(metadataLoss).ToArray();
            if (confirmLoss is null)
            {
                if (CatalogDataLossText.HasCompatibilityAdvisory(loss)) return null;
            }
            else if (loss.Count > 0)
            {
                var available = forExport ? formats.GetExportFormats() : formats.GetSaveFormats();
                var displayName = available.FirstOrDefault(format =>
                    format.FormatId.Equals(formatId, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? formatId;
                if (!await confirmLoss(new CatalogSavePreview(displayName, loss))) return null;
            }
        }

        var metadata = sourceMetadata?.Merge(formatId, source.Metadata) ?? source.Metadata;
        source.VerifyCurrent();
        await WriteWithElevatedRetryAsync(formatId, path, source.Output, metadata, cancellationToken,
            commitElevated, !forExport, source.VerifyCurrent);
        return formatId;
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
        var rows = CatalogWritePreparation.BuildRows(documents, forExport: true);
        var metadataLoss = sourceMetadata?.GetLoss(formatId) ?? [];
        if (confirmLoss is not null)
        {
            var loss = await CatalogWritePreparation.AssessAsync(formats, formatId, path, documents, rows,
                catalogScopeItems, cancellationToken);
            loss = loss.Concat(metadataLoss).ToArray();
            if (loss.Count > 0)
            {
                var displayName = formats.GetExportFormats()
                    .FirstOrDefault(format => format.FormatId.Equals(formatId, StringComparison.OrdinalIgnoreCase))
                    ?.DisplayName ?? formatId;
                if (!await confirmLoss(new CatalogSavePreview(displayName, loss)))
                    return null;
            }
        }
        else if (metadataLoss.Count > 0)
        {
            return null;
        }

        var payload = CatalogWritePreparation.BuildOutput(documents, rows, tagDefinitions, locationDefinitions);
        if (sourceMetadata is not null)
            payload = payload with { Metadata = sourceMetadata.Merge(formatId, payload.Metadata) };
        await WriteWithElevatedRetryAsync(formatId, path, new CatalogRecordCollection(payload.Records), payload.Metadata, cancellationToken,
            commitElevated, allowInPlaceFallback: false);
        return formatId;
    }
}

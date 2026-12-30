using SkyCD.Core.Catalog.Writing;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;
using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.App.Exceptions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;

using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Database.Catalog;

using DocumentProperties = SkyCD.Documents.Collections.PropertiesCollection;

using FsDirectory = SkyCD.IO.FileSystem.Directory;
using TemporaryDirectory = SkyCD.IO.FileSystem.TemporaryDirectory;

namespace SkyCD.App;

/// <summary>
/// What a save would lose in the routed format, used to drive the confirmation dialog.
/// </summary>
public sealed record CatalogSavePreview(string FormatDisplayName, FileFormatDataLossCollection Items);

public sealed class CatalogSaveService(FileFormatManager formats)
{
    /// <summary>
    /// Assesses loss for the target path, asks for confirmation when anything would be lost, and only
    /// then writes. Declining leaves the target file untouched.
    /// </summary>
    public async Task<bool> SaveAsync(
        string path,
        IReadOnlyList<CatalogDocument> documents,
        FileFormatDataLossCollection catalogScopeItems,
        Func<CatalogSavePreview, Task<bool>>? confirmLoss,
        CancellationToken cancellationToken = default,
        bool retryElevatedOnAccessDenied = false,
        string? selectedFormatId = null,
        DocumentProperties? catalogProperties = null) =>
        await WriteDocumentsAsync(path, selectedFormatId, documents, catalogScopeItems, confirmLoss,
            retryElevatedOnAccessDenied && ElevatedCatalogSave.IsSupported ? ElevatedCatalogSave.CommitAsync : null,
            forExport: false, cancellationToken, catalogProperties) is not null;

    private async Task<string?> WriteDocumentsAsync(
        string path,
        string? selectedFormatId,
        IReadOnlyList<CatalogDocument> documents,
        FileFormatDataLossCollection catalogScopeItems,
        Func<CatalogSavePreview, Task<bool>>? confirmLoss,
        Func<string, string, Task<bool>>? commitElevated,
        bool forExport,
        CancellationToken cancellationToken,
        DocumentProperties? catalogProperties)
    {
        var formatId = ResolveWriteFormatId(path, selectedFormatId, forExport);
        var fileName = Path.GetFileName(path);
        if (!forExport && confirmLoss is null)
        {
            var records = new CatalogItemCollection(documents.Select(document =>
                CatalogItemProjection.Read(document, serializeTypedProperties: true)),
                CatalogWritePreparation.BuildProperties(
                    catalogProperties is null ? null : CatalogPropertiesProjection.ReadForAssessment(catalogProperties, null)),
                fileName, formatId);
            var scopeItems = new FileFormatDataLossCollection();
            scopeItems.AddRange(catalogScopeItems);
            scopeItems.AddRange(CatalogWritePreparation.TypedPropertyLoss(documents, catalogProperties));
            var reportedLoss = await formats.AssessDataLossAsync(formatId, fileName, records, scopeItems, cancellationToken);
            if (HasNewCustomWarnings(reportedLoss, scopeItems))
            {
                return null;
            }
        }

        var rows = CatalogWritePreparation.BuildRows(documents, forExport);
        if (confirmLoss is not null)
        {
            var loss = await CatalogWritePreparation.AssessAsync(formats, formatId, path, documents, rows, catalogScopeItems,
                cancellationToken, catalogProperties);
            if (loss.HasLoss && !await ConfirmLossAsync(formatId, forExport, loss, confirmLoss))
            {
                return null;
            }
        }

        var payload = CatalogWritePreparation.BuildOutput(documents, rows, catalogProperties);
        await WriteWithElevatedRetryAsync(formatId, path,
            new CatalogItemCollection(payload.Records, payload.Properties, fileName, formatId), cancellationToken,
            commitElevated, allowInPlaceFallback: !forExport);
        return formatId;
    }

    private Task<bool> ConfirmLossAsync(string formatId, bool forExport, FileFormatDataLossCollection loss,
        Func<CatalogSavePreview, Task<bool>> confirmLoss)
    {
        var available = forExport ? formats.GetExportFormats() : formats.GetSaveFormats();
        var displayName = available.FirstOrDefault(format =>
            format.FormatId.Equals(formatId, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? formatId;
        return confirmLoss(new CatalogSavePreview(displayName, loss));
    }

    private string ResolveWriteFormatId(string path, string? selectedFormatId, bool forExport) =>
        forExport ? formats.ResolveExportFormatId(path, selectedFormatId) :
            formats.ResolveCatalogSaveFormatId(path, selectedFormatId);

    private static bool HasNewCustomWarnings(FileFormatDataLossCollection loss, FileFormatDataLossCollection scope) =>
        loss.CustomReasonCounts.Any(pair => pair.Value > scope.CustomReasonCounts.GetValueOrDefault(pair.Key));

    private async Task WriteWithElevatedRetryAsync(
        string formatId, string path, ICatalog catalog,
        CancellationToken cancellationToken, Func<string, string, Task<bool>>? commitElevated,
        bool allowInPlaceFallback, Action? verifySource = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var destination = Path.GetFullPath(path);
        try
        {
            await formats.WriteCatalogFileAsync(formatId, destination, catalog,
                cancellationToken: cancellationToken, allowInPlaceFallback: allowInPlaceFallback, verifySource: verifySource);
        }
        catch (CatalogSaveIOException destinationError) when (commitElevated is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TemporaryDirectory staging;
            try
            {
                staging = FsDirectory.CreateTempDirectory("skycd-elevate-");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new CatalogSaveStagingException(Path.GetTempPath(), exception, destinationError);
            }

            using (staging)
            {
                var stagedFile = Path.Combine(staging.Path, Path.GetFileName(destination));
                // Keep serialization in this process. The elevated process only commits the bytes.
                await formats.WriteCatalogAsync(formatId, stagedFile, catalog, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                verifySource?.Invoke();
                if (!await commitElevated(stagedFile, destination))
                {
                    throw;
                }
            }
        }
    }

    internal async Task<string?> SaveRepositoryAsync(string path, string? selectedFormatId, CatalogWriteSource source,
        Func<CatalogSavePreview, Task<bool>> confirmLoss, Func<string, string, Task<bool>>? commitElevated, bool forExport,
        bool confirmAllLoss, CancellationToken cancellationToken = default)
    {
        var formatId = ResolveWriteFormatId(path, selectedFormatId, forExport);
        var loss = await formats.AssessDataLossAsync(formatId, Path.GetFileName(path), source.CreateAssessmentView(formatId),
            source.AssessmentLoss, cancellationToken, requireSuccessfulAssessment: true);
        var needsConfirmation = confirmAllLoss ? loss.HasLoss : HasNewCustomWarnings(loss, source.AssessmentLoss);
        if (needsConfirmation && !await ConfirmLossAsync(formatId, forExport, loss, confirmLoss))
        {
            return null;
        }

        source.VerifyCurrent();
        await WriteWithElevatedRetryAsync(formatId, path, source.CreateOutputView(formatId), cancellationToken,
            commitElevated, !forExport, source.VerifyCurrent);
        return formatId;
    }

    public Task ExportAsync(
        string path,
        string? selectedFormatId,
        IReadOnlyList<CatalogDocument> documents,
        FileFormatDataLossCollection catalogScopeItems,
        CancellationToken cancellationToken = default,
        DocumentProperties? catalogProperties = null) =>
        ExportWithElevatedRetryAsync(path, selectedFormatId, documents, catalogScopeItems, null, cancellationToken,
            catalogProperties);

    internal Task<string?> ExportWithElevatedRetryAsync(
        string path,
        string? selectedFormatId,
        IReadOnlyList<CatalogDocument> documents,
        FileFormatDataLossCollection catalogScopeItems,
        Func<string, string, Task<bool>>? commitElevated,
        CancellationToken cancellationToken = default,
        DocumentProperties? catalogProperties = null,
        Func<CatalogSavePreview, Task<bool>>? confirmLoss = null) =>
        WriteDocumentsAsync(path, selectedFormatId, documents, catalogScopeItems, confirmLoss, commitElevated,
            forExport: true, cancellationToken, catalogProperties);
}

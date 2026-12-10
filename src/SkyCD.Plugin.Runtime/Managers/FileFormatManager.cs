using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.Logging;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Plugins;

namespace SkyCD.Plugin.Runtime.Managers;

/// <summary>
/// Shared catalog facade for file-format metadata and read/write operations.
/// </summary>
public sealed partial class FileFormatManager(IEnumerable<IFileFormatPluginCapability> fileFormatProviders,
    ILogger<FileFormatManager>? logger = null, IEnumerable<IHasSecretProperties>? secretPropertyProviders = null,
    Func<string?>? protectionPassword = null)
{
    private readonly HashSet<string> secretPropertyNames = (secretPropertyProviders ??
        fileFormatProviders.OfType<IHasSecretProperties>()).SelectMany(provider => provider.SecretPropertiesNames)
        .Where(name => !string.IsNullOrWhiteSpace(name)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public CatalogDocument ProtectForStorage(CatalogDocument document)
    {
        if (secretPropertyNames.Count == 0)
        {
            return document;
        }

        var password = protectionPassword is null
            ? CatalogPropertyProtection.CatalogPassword ?? CatalogPropertyProtection.DefaultPassword
            : protectionPassword();
        var service = EncryptedPropertyService.Instance;
        using var protection = service.Begin(password, secretPropertyNames);
        PropertiesCollection? protectedProperties = null;
        foreach (var (name, value) in document.Properties)
        {
            var protectedValue = service.Prepare(name, value);
            if (!ReferenceEquals(protectedValue, value))
            {
                protectedProperties ??= new PropertiesCollection(document.Properties);
                protectedProperties[name] = protectedValue;
            }
        }

        if (protectedProperties is null)
        {
            return document;
        }

        CatalogPropertyProtection.UseCatalogPassword(password);
        return document.WithProperties(protectedProperties);
    }

    public FileFormatFilterCollection GetOpenFilters()
    {
        return BuildFilters(GetOpenFormats());
    }

    public FileFormatFilterCollection GetSaveFilters() => GetSaveFilters(out _);

    public FileFormatFilterCollection GetSaveFilters(out IReadOnlyList<FileFormatDescriptor> formats)
    {
        formats = GetCatalogSaveFormats();
        return BuildFilters(formats);
    }

    public IReadOnlyList<FileFormatDescriptor> GetCatalogSaveFormats() =>
        fileFormatProviders
            .Where(static capability => capability.SupportedFormat.CanWrite && !IsExportFormat(capability))
            .Select(static capability => capability.SupportedFormat)
            .OrderByDescending(static format => format.Priority)
            .ThenByDescending(static format => format.FormatId.Equals("legacy-ascd", StringComparison.OrdinalIgnoreCase))
            .ThenBy(static format => format.DisplayName, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(static format => format.FormatId, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public string ResolveCatalogSaveFormatId(string path, string? selectedFormatId)
    {
        var matches = GetCatalogSaveFormats()
            .Select(format => (Format: format, ExtensionLength: format.Extensions
                .Where(extension => MatchesExtension(path, extension))
                .Select(extension => NormalizeExtension(extension).Length)
                .DefaultIfEmpty().Max()))
            .Where(match => match.ExtensionLength > 0)
            .ToList();

        if (selectedFormatId is not null)
        {
            return matches.FirstOrDefault(match =>
                match.Format.FormatId.Equals(selectedFormatId, StringComparison.OrdinalIgnoreCase))
                .Format?.FormatId ?? throw new UnsupportedFileFormatException(path);
        }

        if (matches.Count == 0)
        {
            throw new UnsupportedFileFormatException(path);
        }

        var longestExtension = matches.Max(match => match.ExtensionLength);
        var bestMatches = matches.Where(match => match.ExtensionLength == longestExtension).ToList();
        return bestMatches.Count == 1
            ? bestMatches[0].Format.FormatId
            : throw new AmbiguousCatalogSaveFormatException(path);
    }

    private static bool IsLegacyBinarySaveFormat(FileFormatDescriptor format) =>
        format.FormatId.Equals("legacy-scd-binary", StringComparison.OrdinalIgnoreCase);

    public FileFormatFilterCollection GetExportFilters(out IReadOnlyList<FileFormatDescriptor> formats)
    {
        formats = GetExportFormats();
        return BuildFilters(formats);
    }

    public IReadOnlyList<FileFormatDescriptor> GetOpenFormats()
    {
        return fileFormatProviders
            .Select(static capability => capability.SupportedFormat)
            .Where(static format => format.CanRead)
            .OrderByDescending(static format => format.Priority)
            .ThenBy(static format => format.DisplayName, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(static format => format.FormatId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<FileFormatDescriptor> GetSaveFormats()
    {
        return fileFormatProviders
            .Select(static capability => capability.SupportedFormat)
            .Where(static format => format.CanWrite)
            .OrderByDescending(static format => format.Priority)
            .ThenBy(static format => format.DisplayName, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(static format => format.FormatId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<FileFormatDescriptor> GetRewritableFormats()
    {
        var hasSharedScdReader = GetOpenFormats().Any(static format =>
            format.FormatId.Equals("legacy-scd", StringComparison.OrdinalIgnoreCase));
        return GetSaveFormats()
            .Where(format => format.CanRead || (hasSharedScdReader && IsLegacyBinarySaveFormat(format)))
            .OrderByDescending(static format => format.CanRead)
            .ToList();
    }

    /// <summary>
    /// Write-only export formats. Legacy binary SCD is a catalog save format whose reader is
    /// provided by a separate capability.
    /// </summary>
    public IReadOnlyList<FileFormatDescriptor> GetExportFormats()
    {
        return fileFormatProviders
            .Where(static capability => capability.SupportedFormat.CanWrite && IsExportFormat(capability))
            .Select(static capability => capability.SupportedFormat)
            .OrderByDescending(static format => format.Priority)
            .ThenBy(static format => format.DisplayName, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(static format => format.FormatId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsExportFormat(IFileFormatPluginCapability capability) =>
        capability is IFileExporter ||
        !capability.SupportedFormat.CanRead && !IsLegacyBinarySaveFormat(capability.SupportedFormat);

    public string ResolveExportFormatId(string path, string? selectedFormatId)
    {
        var matches = GetExportFormats()
            .Where(format => format.Extensions.Any(extension => MatchesExtension(path, extension)))
            .ToList();
        var selected = matches.FirstOrDefault(format =>
            format.FormatId.Equals(selectedFormatId, StringComparison.OrdinalIgnoreCase));
        if (selected is not null)
        {
            return selected.FormatId;
        }

        // Some storage providers omit the selected type. The filename is enough only
        // when one exporter handles the extension.
        return selectedFormatId is null && matches.Count == 1
            ? matches[0].FormatId
            : throw new UnsupportedFileFormatException(path);
    }

    public IFileFormatPluginCapability GetInstanceFor(string fileName)
    {
        return GetInstanceFor(fileName, contentStream: null);
    }

    public IFileFormatPluginCapability GetInstanceFor(string fileName, Stream? contentStream) =>
        GetInstanceFor(fileName, contentStream, fileFormatProviders);

    public IFileFormatPluginCapability GetReaderFor(string fileName, Stream? contentStream) =>
        GetInstanceFor(fileName, contentStream, fileFormatProviders.Where(provider => provider.SupportedFormat.CanRead));

    private static IFileFormatPluginCapability GetInstanceFor(string fileName, Stream? contentStream,
        IEnumerable<IFileFormatPluginCapability> providers)
    {
        if (Directory.Exists(fileName))
        {
            foreach (var folderCapability in providers.OfType<IFolderAwareFileFormatCapability>())
            {
                try
                {
                    if (folderCapability.CanHandleFolder(fileName))
                    {
                        return (IFileFormatPluginCapability)folderCapability;
                    }
                }
                catch
                {
                    // Ignore inspection error and evaluate next candidate.
                }
            }

            var folderCandidates = providers
                .Where(capability => capability.SupportedFormat.SupportsFolder)
                .ToList();

            if (folderCandidates.Count > 0)
            {
                return folderCandidates[0];
            }
        }

        var candidates = providers
            .Where(capability => capability.SupportedFormat.Extensions.Any(extension => MatchesExtension(fileName, extension)))
            .OrderByDescending(capability =>
                capability.SupportedFormat.Extensions.Where(extension => MatchesExtension(fileName, extension))
                    .Select(extension => extension.Length).DefaultIfEmpty(0).Max())
            .ToList();

        if (candidates.Count == 0)
        {
            throw new UnsupportedFileFormatException(fileName);
        }

        if (candidates.Count == 1)
        {
            return candidates[0];
        }

        var stream = contentStream;
        FileStream? openedStream = null;
        if (stream is null && File.Exists(fileName))
        {
            try
            {
                openedStream = File.OpenRead(fileName);
                stream = openedStream;
            }
            catch
            {
                // Ignore open failure and fallback to candidates.
            }
        }

        try
        {
            if (stream is not null && stream.CanRead)
            {
                foreach (var candidate in candidates.OfType<IContentAwareFileFormatCapability>())
                {
                    try
                    {
                        if (candidate.CanHandleContent(stream, fileName))
                        {
                            return (IFileFormatPluginCapability)candidate;
                        }
                    }
                    catch
                    {
                        // Ignore inspection error and evaluate next candidate.
                    }
                }
            }
        }
        finally
        {
            openedStream?.Dispose();
        }

        return candidates.FirstOrDefault(static candidate => candidate.SupportedFormat.CanWrite) ?? candidates[0];
    }

    public string GetPreferredSaveExtension(string fallback = "scd")
    {
        return GetCatalogSaveFormats()
                   .SelectMany(static format => format.Extensions)
                   .Select(static extension => extension.Trim().TrimStart('.'))
                   .FirstOrDefault(static extension => !string.IsNullOrWhiteSpace(extension))
               ?? fallback;
    }

    public IReadOnlyList<FileFormatDescriptor> GetReadableFormats()
    {
        return GetOpenFormats();
    }

    public IReadOnlyList<FileFormatDescriptor> GetWritableFormats()
    {
        return GetSaveFormats();
    }

    public string? GetDefaultWritingFormatId(string? sourceFileName) =>
        SelectDefaultFormat(GetCatalogSaveFormats(), sourceFileName);

    public string? GetDefaultExportFormatId(string? sourceFileName) =>
        SelectDefaultFormat(GetExportFormats(), sourceFileName);

    private static string? SelectDefaultFormat(IReadOnlyList<FileFormatDescriptor> formats, string? sourceFileName)
    {
        if (!string.IsNullOrWhiteSpace(sourceFileName))
        {
            var match = formats
                .Select(format => (Format: format, ExtensionLength: format.Extensions
                    .Where(extension => MatchesExtension(sourceFileName, extension))
                    .Select(extension => NormalizeExtension(extension).Length)
                    .DefaultIfEmpty().Max()))
                .Where(candidate => candidate.ExtensionLength > 0)
                .OrderByDescending(candidate => candidate.ExtensionLength)
                .FirstOrDefault().Format;
            if (match is not null)
            {
                return match.FormatId;
            }
        }

        return formats.FirstOrDefault()?.FormatId;
    }

    public string ResolveFormatId(string? explicitFormatId, string path, bool forWrite)
    {
        var formats = forWrite ? GetSaveFormats() : GetOpenFormats();

        if (!string.IsNullOrWhiteSpace(explicitFormatId))
        {
            return formats.Any(format =>
                format.FormatId.Equals(explicitFormatId, StringComparison.OrdinalIgnoreCase))
                ? explicitFormatId
                : throw new FileFormatHandlerResolutionException();
        }

        var extension = Path.GetExtension(path);
        if (string.IsNullOrWhiteSpace(extension))
        {
            if (!forWrite && Directory.Exists(path))
            {
                try
                {
                    var detected = GetReaderFor(path, contentStream: null);
                    if (detected.SupportedFormat.CanRead)
                    {
                        return detected.SupportedFormat.FormatId;
                    }
                }
                catch
                {
                    // Fall through
                }
            }

            throw new FileFormatHandlerResolutionException();
        }

        if (!forWrite && File.Exists(path))
        {
            try
            {
                var detected = GetReaderFor(path, contentStream: null);
                if (detected.SupportedFormat.CanRead)
                {
                    return detected.SupportedFormat.FormatId;
                }
            }
            catch
            {
                // Fall back to extension resolution.
            }
        }

        var byExtension = formats
            .OrderByDescending(format => format.Extensions.Where(candidate => MatchesExtension(path, candidate))
                .Select(candidate => candidate.Length).DefaultIfEmpty(0).Max())
            .ThenByDescending(format => format.CanRead)
            .FirstOrDefault(format => format.Extensions.Any(candidate => MatchesExtension(path, candidate)));

        return byExtension is null ? throw new UnsupportedFileFormatException(path) : byExtension.FormatId;
    }

    /// <summary>
    /// Assesses the catalog data a write would drop. Formats without loss awareness are treated as
    /// representable for entry data, but catalog-scope items are always reported because they are
    /// outside plugin knowledge.
    /// </summary>
    public IReadOnlyList<FileFormatDataLossItem> AssessDataLoss(
        string formatId,
        string? fileName,
        IReadOnlyList<FileFormatDataLossEntry> entries,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems)
    {
        var formatHandler = ResolveHandler(formatId, fileName);
        if (formatHandler is not IDataLossAwareFileFormatCapability aware)
        {
            return catalogScopeItems;
        }

        try
        {
            logger?.LogDebug("Checking data loss for catalog format {FormatId} with provider {Provider}.",
                formatId, formatHandler.GetType().FullName);
            var assessment = aware.AssessDataLoss(new FileFormatDataLossRequest(
                formatId,
                fileName,
                entries,
                catalogScopeItems,
                System.Globalization.CultureInfo.CurrentUICulture.Name));
            var items = aware.PreservesCatalogScope
                ? assessment.Items
                : [.. assessment.Items, .. catalogScopeItems];
            logger?.LogDebug("Data-loss assessment for catalog format {FormatId} reported {ItemCount} items.",
                formatId, items.Count);
            return items;
        }
        catch (Exception exception)
        {
            logger?.LogWarning("Data-loss assessment for catalog format {FormatId} failed ({ExceptionType}) and used the fallback.",
                formatId, exception.GetType().FullName);
            PluginFailure.Publish(formatHandler.GetType(), "assess", exception);
            return catalogScopeItems;
        }
    }

    public async Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
        CancellationToken cancellationToken = default)
    {
        var formatHandler = string.IsNullOrWhiteSpace(request.FormatId) && !string.IsNullOrWhiteSpace(request.FileName)
            ? GetReaderFor(request.FileName, request.Source)
            : ResolveHandler(request.FormatId, request.FileName, request.Source);
        if (!formatHandler.SupportedFormat.CanRead)
        {
            throw new FileFormatNotReadableException(formatHandler.SupportedFormat.FormatId);
        }

        return await ReadAsync(formatHandler, request, cancellationToken).ConfigureAwait(false);
    }

    private async Task<FileFormatReadResult> ReadAsync(IFileFormatPluginCapability formatHandler,
        FileFormatReadRequest request, CancellationToken cancellationToken)
    {
        var formatId = formatHandler.SupportedFormat.FormatId;
        logger?.LogDebug("Reading catalog format {FormatId} with provider {Provider}.",
            formatId, formatHandler.GetType().FullName);
        FileFormatReadResult result;
        try
        {
            using var protection = EncryptedPropertyService.Instance.Begin(
                protectionPassword is null ? CatalogPropertyProtection.DefaultPassword : protectionPassword(),
                secretPropertyNames);
            result = await formatHandler.ReadAsync(request, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            logger?.LogDebug("Catalog format {FormatId} read was canceled.", formatId);
            throw;
        }
        catch (Exception exception)
        {
            logger?.LogWarning("Catalog format {FormatId} read failed ({ExceptionType}).",
                formatId, exception.GetType().FullName);
            PluginFailure.Publish(formatHandler.GetType(), "read", exception);
            throw;
        }
        if (!result.Success)
        {
            logger?.LogWarning("The provider reported that catalog format {FormatId} could not be read.", formatId);
            var failure = new FileFormatReadFailedException(result.Error);
            PluginFailure.Publish(formatHandler.GetType(), "read", failure);
            throw failure;
        }

        logger?.LogDebug("Catalog format {FormatId} read completed.", formatId);
        return result;
    }

    /// <summary>Writes beside the destination and replaces it only after successful serialization.</summary>
    public Task<FileFormatWriteResult> WriteFileAsync(string formatId, string path, object payload,
        IProgress<int>? progress = null, CancellationToken cancellationToken = default,
        IReadOnlyList<FileFormatDataLossItem>? catalogScopeItems = null) =>
        WriteFileAsync(formatId, path, payload, overwrite: true, progress, cancellationToken, catalogScopeItems);

    public Task<FileFormatWriteResult> WriteFileAsync(string formatId, string path, object payload,
        bool overwrite, IProgress<int>? progress = null, CancellationToken cancellationToken = default,
        IReadOnlyList<FileFormatDataLossItem>? catalogScopeItems = null) =>
        WriteFileAsync(formatId, path, payload, overwrite, preserveInputOrder: false, progress, cancellationToken,
            catalogScopeItems);

    public async Task<FileFormatWriteResult> WriteFileAsync(string formatId, string path, object payload,
        bool overwrite, bool preserveInputOrder, IProgress<int>? progress = null,
        CancellationToken cancellationToken = default,
        IReadOnlyList<FileFormatDataLossItem>? catalogScopeItems = null, bool allowInPlaceFallback = true)
    {
        var destination = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(destination)!;
        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new CatalogSaveIOException(directory, exception);
        }

        var temporary = Path.Combine(directory, $".{Path.GetFileName(destination)}.{Guid.NewGuid():N}.tmp");
        try
        {
            FileFormatWriteResult result;
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                result = await WriteAsync(new FileFormatWriteRequest
                {
                    FormatId = formatId,
                    FileName = Path.GetFileName(destination),
                    Target = stream,
                    Payload = payload,
                    Progress = progress,
                    CatalogScopeItems = catalogScopeItems ?? [],
                    PreserveInputOrder = preserveInputOrder
                }, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite);
            return result;
        }
        catch (UnauthorizedAccessException) when (allowInPlaceFallback && overwrite && IsReplaceOnly(destination))
        {
            // The folder denies creating siblings but the catalog file itself is writable, so the
            // advertised writability still holds: serialize fully to memory first, so a format error
            // can never touch the destination, then replace its bytes in place.
            return await WriteInPlaceAsync(formatId, destination, payload, progress, cancellationToken,
                catalogScopeItems, preserveInputOrder);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new CatalogSaveIOException(directory, exception);
        }
        finally
        {
            TryDeleteTempFile(temporary);
        }
    }

    private async Task<FileFormatWriteResult> WriteInPlaceAsync(
        string formatId,
        string destination,
        object payload,
        IProgress<int>? progress,
        CancellationToken cancellationToken,
        IReadOnlyList<FileFormatDataLossItem>? catalogScopeItems,
        bool preserveInputOrder)
    {
        using var buffer = new MemoryStream();
        var result = await WriteAsync(new FileFormatWriteRequest
        {
            FormatId = formatId,
            FileName = Path.GetFileName(destination),
            Target = buffer,
            Payload = payload,
            Progress = progress,
            CatalogScopeItems = catalogScopeItems ?? [],
            PreserveInputOrder = preserveInputOrder
        }, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            await File.WriteAllBytesAsync(destination, buffer.ToArray(), cancellationToken);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new CatalogSaveIOException(Path.GetDirectoryName(destination)!, exception);
        }

        return result;
    }

    private static bool IsReplaceOnly(string destination)
    {
        if (!File.Exists(destination))
        {
            return false;
        }

        try
        {
            using (File.Open(destination, FileMode.Open, FileAccess.Write, FileShare.None))
            {
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void TryDeleteTempFile(string temporary)
    {
        // A leftover temp file must never mask or replace the save result.
        try
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
        CancellationToken cancellationToken = default)
    {
        var currentPassword = protectionPassword is null ? CatalogPropertyProtection.CatalogPassword : protectionPassword();
        var nextPassword = protectionPassword is null ? CatalogPropertyProtection.NextSavePassword : null;
        var fallbackPassword = protectionPassword is null ? CatalogPropertyProtection.DefaultPassword : null;
        return WriteAsync(request, nextPassword ?? currentPassword ?? fallbackPassword,
            nextPassword is null ? null : currentPassword, allowRead: true, cancellationToken);
    }

    /// <summary>Writes an export with the captured password and without writer-side decryption.</summary>
    public Task<FileFormatWriteResult> WriteCatalogPartAsync(FileFormatWriteRequest request, string? snapshotPassword,
        CancellationToken cancellationToken = default) =>
        WriteAsync(request, snapshotPassword, previousPassword: null, allowRead: false, cancellationToken);

    private async Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
        string? password, string? previousPassword, bool allowRead, CancellationToken cancellationToken)
    {
        var formatHandler = ResolveHandler(request.FormatId, request.FileName);
        if (!formatHandler.SupportedFormat.CanWrite)
        {
            throw new FileFormatReadOnlyException(formatHandler.SupportedFormat.FormatId);
        }

        var formatId = formatHandler.SupportedFormat.FormatId;
        logger?.LogDebug("Writing catalog format {FormatId} with provider {Provider}.",
            formatId, formatHandler.GetType().FullName);
        using var protection = EncryptedPropertyService.Instance.Begin(password, secretPropertyNames,
            previousPassword, allowRead);
        var preparedPayload = CatalogPropertyPayload.Prepare(request.Payload, EncryptedPropertyService.Instance);
        if (!ReferenceEquals(preparedPayload, request.Payload))
        {
            request = new FileFormatWriteRequest
            {
                CatalogScopeItems = request.CatalogScopeItems,
                FileName = request.FileName,
                FormatId = request.FormatId,
                Payload = preparedPayload,
                PreserveInputOrder = request.PreserveInputOrder,
                Progress = request.Progress,
                Target = request.Target
            };
        }

        FileFormatWriteResult result;
        try
        {
            result = await formatHandler.WriteAsync(request, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            logger?.LogDebug("Catalog format {FormatId} write was canceled.", formatId);
            throw;
        }
        catch (Exception exception)
        {
            logger?.LogWarning("Catalog format {FormatId} write failed ({ExceptionType}).",
                formatId, exception.GetType().FullName);
            PluginFailure.Publish(formatHandler.GetType(), "write", exception);
            throw;
        }

        if (!result.Success)
        {
            logger?.LogWarning("The provider reported that catalog format {FormatId} could not be written.", formatId);
            var failure = new FileFormatWriteFailedException(result.Error);
            PluginFailure.Publish(formatHandler.GetType(), "write", failure);
            throw failure;
        }

        logger?.LogDebug("Catalog format {FormatId} write completed.", formatId);
        return result;
    }

    /// <summary>Returns the provider selected by format identifier.</summary>
    public IFileFormatPluginCapability GetWriterForFormat(string formatId) => ResolveHandler(formatId, fileName: null);

    /// <summary>Returns the provider selected by the same format and filename lookup as a write.</summary>
    public IFileFormatPluginCapability GetWriterForFormat(string formatId, string? fileName) =>
        ResolveHandler(formatId, fileName);

    private IFileFormatPluginCapability ResolveHandler(string? formatId, string? fileName, Stream? contentStream = null)
    {
        if (!string.IsNullOrWhiteSpace(formatId))
        {
            var byFormatId = fileFormatProviders.FirstOrDefault(capability =>
                capability.SupportedFormat.FormatId.Equals(formatId, StringComparison.OrdinalIgnoreCase));
            if (byFormatId is not null)
            {
                return byFormatId;
            }
        }

        return !string.IsNullOrWhiteSpace(fileName)
            ? GetInstanceFor(fileName, contentStream)
            : throw new FileFormatHandlerResolutionException();
    }

    private static FileFormatFilterCollection BuildFilters(IReadOnlyList<FileFormatDescriptor> formats)
    {
        var filters = formats
            .Select(format => new FilePickerFileType(format.DisplayName)
            {
                Patterns = format.Extensions
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(static extension => NormalizePattern(extension))
                    .ToArray(),
                MimeTypes = format.MimeTypes
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
            })
            .ToArray();

        return new FileFormatFilterCollection(filters);
    }

    private static string NormalizePattern(string extension)
    {
        var trimmed = extension.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return "*.*";
        }

        var normalized = trimmed.StartsWith('.') ? trimmed : $".{trimmed}";
        return $"*{normalized}";
    }

    private static bool MatchesExtension(string fileName, string extension)
    {
        var normalized = NormalizeExtension(extension);
        return normalized.Length > 1 && fileName.EndsWith(normalized, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return string.Empty;
        }

        var trimmed = extension.Trim();
        if (trimmed.StartsWith("*.", StringComparison.Ordinal))
        {
            trimmed = trimmed[1..];
        }
        else if (trimmed.StartsWith("*", StringComparison.Ordinal))
        {
            trimmed = trimmed[1..];
        }

        return trimmed.StartsWith(".", StringComparison.Ordinal) ? trimmed : $".{trimmed}";
    }
}

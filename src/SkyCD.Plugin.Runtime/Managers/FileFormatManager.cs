using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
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
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Managers;

/// <summary>
/// Shared catalog facade for file-format metadata and read/write operations.
/// </summary>
public sealed partial class FileFormatManager(IEnumerable<IPluginCapability> fileFormatProviders,
    ILogger<FileFormatManager>? logger = null, IEnumerable<IHasSecretProperties>? secretPropertyProviders = null,
    Func<string?>? protectionPassword = null, Func<IPluginCapability, string?>? resolvePluginId = null)
{
    private readonly HashSet<string> secretPropertyNames = (secretPropertyProviders ??
        fileFormatProviders.OfType<IHasSecretProperties>()).SelectMany(provider => provider.SecretPropertiesNames)
        .Where(name => !string.IsNullOrWhiteSpace(name)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static readonly ConditionalWeakTable<Exception, string> FailurePluginIds = new();

    /// <summary>Returns the discovered plugin that failed while reading or writing a catalog.</summary>
    public static string? GetFailurePluginId(Exception exception) =>
        FailurePluginIds.TryGetValue(exception, out var pluginId) ? pluginId : null;

    private void RememberFailureOwner(IPluginCapability provider, Exception exception)
    {
        if (resolvePluginId?.Invoke(provider) is { } pluginId)
        {
            FailurePluginIds.AddOrUpdate(exception, pluginId);
        }
    }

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
            var protectedValue = service.PrepareCatalogProperty(name, value);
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
        fileFormatProviders.OfType<IFileWriter>().Where(static writer => writer is not IFileExporter)
            .Select(static writer => writer.SupportedFormat)
            .OrderByDescending(static format => format.Priority)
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

    public FileFormatFilterCollection GetExportFilters(out IReadOnlyList<FileFormatDescriptor> formats)
    {
        formats = GetExportFormats();
        return BuildFilters(formats);
    }

    public IReadOnlyList<FileFormatDescriptor> GetOpenFormats() =>
        OrderFormats(fileFormatProviders.OfType<IFileReader>().Select(static reader => reader.SupportedFormat));

    public IReadOnlyList<FileFormatDescriptor> GetSaveFormats() =>
        OrderFormats(fileFormatProviders.OfType<IFileWriter>().Select(static writer => writer.SupportedFormat));

    public IReadOnlyList<FileFormatDescriptor> GetRewritableFormats()
    {
        var readerExtensions = GetOpenFormats().SelectMany(format => format.Extensions
            .Select(NormalizeExtension)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return GetCatalogSaveFormats().Where(format => format.Extensions
            .Any(extension => readerExtensions.Contains(NormalizeExtension(extension))))
            .OrderByDescending(format => format.Priority)
            .ThenByDescending(format => format.CanRead)
            .ToArray();
    }

    public IReadOnlyList<FileFormatDescriptor> GetExportFormats() =>
        OrderFormats(fileFormatProviders.OfType<IFileExporter>().Select(static writer => writer.SupportedFormat));

    private static IReadOnlyList<FileFormatDescriptor> OrderFormats(IEnumerable<FileFormatDescriptor> formats) =>
        formats.OrderByDescending(static format => format.Priority)
            .ThenBy(static format => format.DisplayName, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(static format => format.FormatId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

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

    public IFileReader GetReaderFor(string fileName, Stream? contentStream = null) =>
        GetReaderFor(fileName, contentStream, fileFormatProviders.OfType<IFileReader>());

    private static IFileReader GetReaderFor(string fileName, Stream? contentStream, IEnumerable<IFileReader> readers)
    {
        if (Directory.Exists(fileName))
        {
            foreach (var folderCapability in readers.OfType<IFolderAwareFileFormatCapability>())
            {
                try
                {
                    if (folderCapability.CanHandleFolder(fileName))
                    {
                        return (IFileReader)folderCapability;
                    }
                }
                catch
                {
                    // Ignore inspection error and evaluate next candidate.
                }
            }

            var folderCandidates = readers
                .Where(capability => capability.SupportedFormat.SupportsFolder)
                .ToList();

            if (folderCandidates.Count > 0)
            {
                return folderCandidates[0];
            }
        }

        var candidates = readers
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
                            return (IFileReader)candidate;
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

        return candidates[0];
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
                .ThenByDescending(candidate => candidate.Format.Priority)
                .ThenByDescending(candidate => candidate.Format.CanRead)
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

    public async Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(
        string formatId, string fileName, IAsyncEnumerable<CatalogRecord> records,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems, CancellationToken cancellationToken,
        bool requireSuccessfulAssessment = false) =>
        await AssessDataLossAsync(formatId, fileName,
            new MaterializedCatalogRepository(await CaptureRecordsAsync(records, cancellationToken).ConfigureAwait(false),
                null, false, null),
            catalogScopeItems, cancellationToken, requireSuccessfulAssessment).ConfigureAwait(false);

    public async Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(
        string formatId, string fileName, IReadOnlyCatalogRepository catalog,
        IReadOnlyList<FileFormatDataLossItem> catalogScopeItems, CancellationToken cancellationToken,
        bool requireSuccessfulAssessment = false)
    {
        var writer = GetWriterForFormat(formatId, fileName);
        try
        {
            var entryLoss = await writer.AssessDataLossAsync(fileName, catalog, cancellationToken)
                .ConfigureAwait(false);
            var assessed = entryLoss.Select(item => (item.Category, item.Name)).ToHashSet();
            return [.. entryLoss.Where(item => item.AffectedCount > 0),
                .. catalogScopeItems.Where(item => !assessed.Contains((item.Category, item.Name)))];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (requireSuccessfulAssessment)
            {
                RememberFailureOwner(writer, exception);
                PluginFailure.Publish(writer.GetType(), "assess", exception);
                throw;
            }

            logger?.LogWarning("Data-loss assessment for catalog format {FormatId} failed ({ExceptionType}) and used the fallback.",
                formatId, exception.GetType().FullName);
            PluginFailure.Publish(writer.GetType(), "assess", exception);
            return catalogScopeItems;
        }
    }

    public FileReadResult
        ReadCatalog(string sourcePath, string? formatId = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var provider = formatId is null
            ? GetReaderFor(sourcePath)
            : fileFormatProviders.OfType<IFileReader>().FirstOrDefault(reader =>
                reader.SupportedFormat.FormatId.Equals(formatId, StringComparison.OrdinalIgnoreCase))
                ?? throw new FileFormatNotReadableException(formatId);
        return ReadCatalog(provider, sourcePath, cancellationToken);
    }

    private FileReadResult
        ReadCatalog(IFileReader provider, string sourcePath, CancellationToken cancellationToken)
    {
        var metadata = new Dictionary<string, object?>(StringComparer.Ordinal);
        return new FileReadResult(ReadCatalogRecordsAsync(provider, sourcePath, metadata, cancellationToken),
            new ReadOnlyDictionary<string, object?>(metadata));
    }

    private async IAsyncEnumerable<CatalogRecord> ReadCatalogRecordsAsync(IFileReader provider, string sourcePath,
        Dictionary<string, object?> metadata, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var formatId = provider.SupportedFormat.FormatId;
        logger?.LogDebug("Reading catalog format {FormatId} with provider {Provider}.",
            formatId, provider.GetType().FullName);
        var password = protectionPassword is null ? CatalogPropertyProtection.DefaultPassword : protectionPassword();
        var encryption = EncryptedPropertyService.Instance;
        IAsyncEnumerator<CatalogRecord> reader;
        IReadOnlyDictionary<string, object?> sourceMetadata;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var protection = encryption.Begin(password, secretPropertyNames);
            var source = provider.ReadAsync(sourcePath, cancellationToken);
            reader = source.Records.GetAsyncEnumerator(cancellationToken);
            sourceMetadata = source.Metadata;
        }
        catch (InvalidDataException exception)
        {
            throw ReportInvalidCatalogData(provider, exception);
        }
        catch (Exception exception)
        {
            ReportReadFailure(provider, exception);
            throw;
        }

        var readFailed = false;
        try
        {
            while (true)
            {
                CatalogRecord record;
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // A suspended iterator resumes in the caller's context. Apply protection to each
                    // provider call without leaving it active while the caller handles the item.
                    using var protection = encryption.Begin(password, secretPropertyNames);
                    if (!await reader.MoveNextAsync().ConfigureAwait(false))
                    {
                        foreach (var (key, value) in sourceMetadata)
                        {
                            metadata.Add(key, value is JsonElement element ? element.Clone() : value);
                        }

                        break;
                    }

                    record = reader.Current;
                }
                catch (InvalidDataException exception)
                {
                    readFailed = true;
                    throw ReportInvalidCatalogData(provider, exception);
                }
                catch (Exception exception)
                {
                    readFailed = true;
                    ReportReadFailure(provider, exception);
                    throw;
                }

                yield return record;
            }
        }
        finally
        {
            try
            {
                using var protection = encryption.Begin(password, secretPropertyNames);
                await reader.DisposeAsync().ConfigureAwait(false);
            }
            catch (InvalidDataException exception) when (!readFailed)
            {
                throw ReportInvalidCatalogData(provider, exception);
            }
            catch (Exception exception)
            {
                ReportReadFailure(provider, exception);
                if (!readFailed)
                {
                    throw;
                }
            }
        }

        logger?.LogDebug("Catalog format {FormatId} read completed.", formatId);
    }

    private FileFormatReadFailedException ReportInvalidCatalogData(IFileReader provider,
        InvalidDataException exception)
    {
        var failure = new FileFormatReadFailedException(exception.Message, exception);
        ReportReadFailure(provider, failure);
        return failure;
    }

    private void ReportReadFailure(IFileReader provider, Exception exception)
    {
        var formatId = provider.SupportedFormat.FormatId;
        if (exception is OperationCanceledException)
        {
            logger?.LogDebug("Catalog format {FormatId} read was canceled.", formatId);
            return;
        }

        logger?.LogWarning("Catalog format {FormatId} read failed ({ExceptionType}).",
            formatId, exception.GetType().FullName);
        RememberFailureOwner(provider, exception);
        PluginFailure.Publish(provider.GetType(), "read", exception);
    }

    /// <summary>Writes a catalog beside the destination and replaces it after successful serialization.</summary>
    public async Task WriteCatalogFileAsync(string formatId, string path, IAsyncEnumerable<CatalogRecord> records,
        IReadOnlyDictionary<string, object?>? metadata = null, bool overwrite = true,
        CancellationToken cancellationToken = default, bool allowInPlaceFallback = true) =>
        await WriteCatalogFileAsync(formatId, path,
            new MaterializedCatalogRepository(await CaptureRecordsAsync(records, cancellationToken).ConfigureAwait(false),
                null, false, metadata),
            overwrite, cancellationToken, allowInPlaceFallback).ConfigureAwait(false);

    public async Task WriteCatalogFileAsync(string formatId, string path, IReadOnlyCatalogRepository catalog,
        bool overwrite = true, CancellationToken cancellationToken = default, bool allowInPlaceFallback = true)
    {
        var destination = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(destination)!;
        DirectoryInfo? staging = null;
        try
        {
            try
            {
                Directory.CreateDirectory(directory);
                var stagingPath = Path.Combine(directory, $".skycd-save-{Guid.NewGuid():N}");
                staging = OperatingSystem.IsWindows()
                    ? Directory.CreateDirectory(stagingPath)
                    : Directory.CreateDirectory(stagingPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            catch (UnauthorizedAccessException) when (allowInPlaceFallback && overwrite && IsReplaceOnly(destination))
            {
                staging = Directory.CreateTempSubdirectory("skycd-save-");
            }

            var target = Path.Combine(staging.FullName, Path.GetFileName(destination));
            await WriteCatalogAsync(formatId, target, catalog, cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                File.Move(target, destination, overwrite);
            }
            catch (UnauthorizedAccessException) when (allowInPlaceFallback && overwrite && IsReplaceOnly(destination))
            {
                cancellationToken.ThrowIfCancellationRequested();
                await using var source = File.OpenRead(target);
                await using var output = new FileStream(destination, FileMode.Open, FileAccess.Write, FileShare.None);
                // Finish the in-place commit once the existing file is open for replacement.
                await source.CopyToAsync(output).ConfigureAwait(false);
                output.SetLength(output.Position);
            }
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new CatalogSaveIOException(directory, exception);
        }
        finally
        {
            if (staging is not null)
            {
                TryDeleteStagingDirectory(staging.FullName);
            }
        }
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

    private static void TryDeleteStagingDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    public async Task<long> WriteCatalogAsync(string formatId, string destinationPath,
        IAsyncEnumerable<CatalogRecord> records, IReadOnlyDictionary<string, object?>? metadata = null,
        CancellationToken cancellationToken = default) =>
        await WriteCatalogAsync(formatId, destinationPath,
            new MaterializedCatalogRepository(await CaptureRecordsAsync(records, cancellationToken).ConfigureAwait(false),
                null, false, metadata), cancellationToken).ConfigureAwait(false);

    public Task<long> WriteCatalogAsync(string formatId, string destinationPath,
        IReadOnlyCatalogRepository catalog, CancellationToken cancellationToken = default) =>
        WriteCatalogAsync(formatId, destinationPath, catalog, BeginWriteProtection, cancellationToken);

    public async Task<long> WriteCatalogPartAsync(string formatId, string destinationPath,
        IAsyncEnumerable<CatalogRecord> records, IReadOnlyDictionary<string, object?>? metadata,
        string? snapshotPassword, CancellationToken cancellationToken = default) =>
        await WriteCatalogPartAsync(formatId, destinationPath,
            new MaterializedCatalogRepository(await CaptureRecordsAsync(records, cancellationToken).ConfigureAwait(false),
                null, true, metadata), snapshotPassword, cancellationToken).ConfigureAwait(false);

    public Task<long> WriteCatalogPartAsync(string formatId, string destinationPath,
        IReadOnlyCatalogRepository catalog, string? snapshotPassword, CancellationToken cancellationToken = default) =>
        WriteCatalogAsync(formatId, destinationPath, catalog,
            () => EncryptedPropertyService.Instance.Begin(snapshotPassword, secretPropertyNames, allowRead: false),
            cancellationToken);

    private async Task<long> WriteCatalogAsync(string formatId, string destinationPath,
        IReadOnlyCatalogRepository catalog, Func<EncryptedPropertyService.Operation> beginProtection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var provider = GetWriterForFormat(formatId, Path.GetFileName(destinationPath));
        logger?.LogDebug("Writing catalog format {FormatId} with provider {Provider}.",
            formatId, provider.GetType().FullName);
        using var protection = beginProtection();
        try
        {
            var bytes = await provider.WriteAsync(destinationPath, new PreparedCatalogRepository(catalog), cancellationToken)
                .ConfigureAwait(false);
            logger?.LogDebug("Catalog format {FormatId} write completed.", formatId);
            return bytes;
        }
        catch (Exception exception)
        {
            ReportWriteFailure(provider, exception);
            throw;
        }
    }

    private static async Task<List<CatalogRecord>> CaptureRecordsAsync(IAsyncEnumerable<CatalogRecord> records,
        CancellationToken cancellationToken)
    {
        var captured = new List<CatalogRecord>();
        await foreach (var record in records.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            captured.Add(record);
        }

        return captured;
    }

    private sealed class PreparedCatalogRepository(IReadOnlyCatalogRepository catalog) : IReadOnlyCatalogRepository
    {
        public string? CatalogPath => catalog.CatalogPath;
        public bool IsTemporary => catalog.IsTemporary;
        public IReadOnlyDictionary<string, object?>? Metadata => catalog.Metadata;
        public IQueryable<CatalogRecord> QueryDocuments() => catalog.QueryDocuments();

        public IAsyncEnumerable<CatalogRecord> ReadDocumentsAsync(CancellationToken cancellationToken = default) =>
            PrepareCatalogRecordsAsync(catalog.ReadDocumentsAsync(cancellationToken), cancellationToken);
    }

    private static async IAsyncEnumerable<CatalogRecord> PrepareCatalogRecordsAsync(IAsyncEnumerable<CatalogRecord> records,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var record in records.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Dictionary<string, object?>? protectedProperties = null;
            foreach (var (name, value) in record.Properties)
            {
                var protectedValue = EncryptedPropertyService.Instance.PrepareCatalogProperty(name, value);
                if (!ReferenceEquals(protectedValue, value))
                {
                    protectedProperties ??= new Dictionary<string, object?>(record.Properties, StringComparer.Ordinal);
                    protectedProperties[name] = protectedValue;
                }
            }

            yield return protectedProperties is null ? record : record with { Properties = protectedProperties };
        }
    }

    private EncryptedPropertyService.Operation BeginWriteProtection()
    {
        var currentPassword = protectionPassword is null ? CatalogPropertyProtection.CatalogPassword : protectionPassword();
        var nextPassword = protectionPassword is null ? CatalogPropertyProtection.NextSavePassword : null;
        var fallbackPassword = protectionPassword is null ? CatalogPropertyProtection.DefaultPassword : null;
        return EncryptedPropertyService.Instance.Begin(
            nextPassword ?? currentPassword ?? fallbackPassword,
            secretPropertyNames, nextPassword is null ? null : currentPassword);
    }

    private void ReportWriteFailure(IFileWriter provider, Exception exception)
    {
        var formatId = provider.SupportedFormat.FormatId;
        if (exception is OperationCanceledException)
        {
            logger?.LogDebug("Catalog format {FormatId} write was canceled.", formatId);
            return;
        }

        logger?.LogWarning("Catalog format {FormatId} write failed ({ExceptionType}).",
            formatId, exception.GetType().FullName);
        RememberFailureOwner(provider, exception);
        PluginFailure.Publish(provider.GetType(), "write", exception);
    }

    /// <summary>Returns the writer for the specified format or file name.</summary>
    public IFileWriter GetWriterForFormat(string formatId, string? fileName = null)
    {
        var writers = fileFormatProviders.OfType<IFileWriter>();
        var writer = writers.FirstOrDefault(candidate =>
            candidate.SupportedFormat.FormatId.Equals(formatId, StringComparison.OrdinalIgnoreCase));
        if (writer is null && fileName is not null)
        {
            writer = writers.Where(candidate => candidate.SupportedFormat.Extensions.Any(extension => MatchesExtension(fileName, extension)))
                .OrderByDescending(candidate => candidate.SupportedFormat.Priority).FirstOrDefault();
        }

        return writer ?? throw new FileFormatReadOnlyException(formatId);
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

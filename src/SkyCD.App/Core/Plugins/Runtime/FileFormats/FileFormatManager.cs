using SkyCD.Plugin.Runtime.Managers;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.Logging;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.SDK.FileFormats.Detection;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Database.Catalog.Properties.Security;
using SkyCD.SDK.Plugins;

using SkyCD.SDK.Database.Catalog;

using FsDirectory = SkyCD.IO.FileSystem.Directory;
using TemporaryDirectory = SkyCD.IO.FileSystem.TemporaryDirectory;

namespace SkyCD.Core.Plugins.Runtime.FileFormats;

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

    internal IReadOnlySet<string> SecretPropertyNames => secretPropertyNames;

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
            var hasBaseline = document.Properties.TryGetOriginalStoredValue(name, out var baseline);
            var protectedValue = service.PrepareCatalogProperty(name, value, hasBaseline, baseline);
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
        return document.WithStorageProperties(protectedProperties);
    }

    public CatalogPropertiesDocument ProtectForStorage(CatalogPropertiesDocument document)
    {
        var password = protectionPassword is null
            ? CatalogPropertyProtection.CatalogPassword ?? CatalogPropertyProtection.DefaultPassword
            : protectionPassword();
        var service = EncryptedPropertyService.Instance;
        using var protection = service.Begin(password, secretPropertyNames);
        PropertiesCollection? protectedProperties = null;
        foreach (var (name, value) in document.Properties)
        {
            var hasBaseline = document.Properties.TryGetOriginalStoredValue(name, out var baseline);
            var protectedValue = service.PrepareCatalogScopeProperty(name, value, hasBaseline, baseline);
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
        return document.WithStorageProperties(protectedProperties);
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
        fileFormatProviders.OfType<IFileWriterCapability>().Where(static writer => writer is not IFileExporterCapability)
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
        OrderFormats(fileFormatProviders.OfType<IFileReaderCapability>().Select(static reader => reader.SupportedFormat));

    public IReadOnlyList<FileFormatDescriptor> GetSaveFormats() =>
        OrderFormats(fileFormatProviders.OfType<IFileWriterCapability>().Select(static writer => writer.SupportedFormat));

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
        OrderFormats(fileFormatProviders.OfType<IFileExporterCapability>().Select(static writer => writer.SupportedFormat));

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

    public IFileReaderCapability GetReaderFor(string fileName, Stream? contentStream = null) =>
        GetReaderFor(fileName, contentStream, fileFormatProviders.OfType<IFileReaderCapability>());

    private static IFileReaderCapability GetReaderFor(string fileName, Stream? contentStream, IEnumerable<IFileReaderCapability> readers)
    {
        if (Directory.Exists(fileName))
        {
            foreach (var folderCapability in readers.OfType<IFolderAwareFileFormatCapability>())
            {
                try
                {
                    if (folderCapability.CanHandleFolder(fileName))
                    {
                        return (IFileReaderCapability)folderCapability;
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
                            return (IFileReaderCapability)candidate;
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

    public string? GetPreferredSaveExtension(string? fallback = null)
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

    public async Task<FileFormatDataLossCollection> AssessDataLossAsync(
        string formatId, string fileName, ICatalog catalog,
        FileFormatDataLossCollection catalogScopeItems, CancellationToken cancellationToken,
        bool requireSuccessfulAssessment = false)
    {
        var writer = GetWriterForFormat(formatId, fileName);
        try
        {
            var entryLoss = await writer.AssessDataLossAsync(fileName, catalog, cancellationToken)
                .ConfigureAwait(false);
            var fallback = new FileFormatDataLossCollection();
            fallback.AddRange(catalogScopeItems);
            AddCatalogMetadataFallback(fallback, catalog);
            var result = new FileFormatDataLossCollection();
            result.AddRange(entryLoss);
            foreach (var (category, count) in fallback.CategoryCounts)
                if (!result.ContainsKey(category)) result.Add(category, count);
            foreach (var (reason, count) in fallback.CustomReasonCounts)
                if (!result.ContainsKey(reason)) result.Add(reason, count);
            return result;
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
            var fallback = new FileFormatDataLossCollection();
            fallback.AddRange(catalogScopeItems);
            AddCatalogMetadataFallback(fallback, catalog);
            return fallback;
        }
    }

    private static void AddCatalogMetadataFallback(FileFormatDataLossCollection loss, ICatalog catalog)
    {
        // A writer that has assessed the catalog metadata can explicitly acknowledge zero loss.
        loss.Add(FileFormatDataLossCategories.CatalogMetadata, catalog.Properties.Count);
    }

    public Task<ICatalog> ReadCatalog(string sourcePath, string? formatId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var provider = formatId is null
            ? GetReaderFor(sourcePath)
            : fileFormatProviders.OfType<IFileReaderCapability>().FirstOrDefault(reader =>
                reader.SupportedFormat.FormatId.Equals(formatId, StringComparison.OrdinalIgnoreCase))
                ?? throw new FileFormatNotReadableException(formatId);
        return ReadCatalogIntoNewCatalogAsync(provider, sourcePath, cancellationToken);
    }

    private async Task<ICatalog> ReadCatalogIntoNewCatalogAsync(IFileReaderCapability provider, string sourcePath,
        CancellationToken cancellationToken)
    {
        var catalog = new CatalogItemCollection([], fileName: Path.GetFileName(sourcePath),
            fileFormatId: provider.SupportedFormat.FormatId);
        await ReadCatalog(provider, sourcePath, catalog, cancellationToken).ConfigureAwait(false);
        return catalog;
    }

    private Task ReadCatalog(IFileReaderCapability provider, string sourcePath, ICatalog catalog,
        CancellationToken cancellationToken) =>
        ReadCatalogCoreAsync(provider, sourcePath, catalog, cancellationToken);

    private async Task ReadCatalogCoreAsync(IFileReaderCapability provider, string sourcePath, ICatalog catalog,
        CancellationToken cancellationToken)
    {
        var formatId = provider.SupportedFormat.FormatId;
        logger?.LogDebug("Reading catalog format {FormatId} with provider {Provider}.",
            formatId, provider.GetType().FullName);
        var password = protectionPassword is null ? CatalogPropertyProtection.DefaultPassword : protectionPassword();
        using var protection = EncryptedPropertyService.Instance.Begin(password, secretPropertyNames);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await provider.ReadAsync(sourcePath, catalog, cancellationToken).ConfigureAwait(false);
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

        logger?.LogDebug("Catalog format {FormatId} read completed.", formatId);
    }

    private FileFormatReadFailedException ReportInvalidCatalogData(IFileReaderCapability provider,
        InvalidDataException exception)
    {
        var failure = new FileFormatReadFailedException(exception.Message, exception);
        ReportReadFailure(provider, failure);
        return failure;
    }

    private void ReportReadFailure(IFileReaderCapability provider, Exception exception)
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
    public async Task WriteCatalogFileAsync(string formatId, string path, ICatalog catalog,
        bool overwrite = true, CancellationToken cancellationToken = default,
        bool allowInPlaceFallback = true, Action? verifySource = null)
    {
        var destination = Path.GetFullPath(path);
        try
        {
            await WriteCatalogFileCoreAsync(destination,
                staged => WriteCatalogAsync(formatId, staged, catalog, cancellationToken),
                overwrite, allowInPlaceFallback, verifySource, cancellationToken).ConfigureAwait(false);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new CatalogSaveIOException(Path.GetDirectoryName(destination)!, exception);
        }
    }

    internal Task<long> WriteNewCatalogFileAsync(string formatId, string path, ICatalog catalog,
        string? snapshotPassword, Action? verifySource, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        verifySource?.Invoke();
        return WriteCatalogFileCoreAsync(Path.GetFullPath(path),
            staged => WriteCatalogPartAsync(formatId, staged, catalog, snapshotPassword, cancellationToken),
            overwrite: false, allowInPlaceFallback: false, verifySource, cancellationToken);
    }

    private static async Task<long> WriteCatalogFileCoreAsync(string destination, Func<string, Task<long>> writeStage,
        bool overwrite, bool allowInPlaceFallback, Action? verifySource, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(destination)!;
        TemporaryDirectory staging;
        try
        {
            Directory.CreateDirectory(directory);
            staging = FsDirectory.CreateTempDirectory(".skycd-save-", directory);
        }
        catch (UnauthorizedAccessException) when (allowInPlaceFallback && overwrite && IsReplaceOnly(destination))
        {
            staging = FsDirectory.CreateTempDirectory("skycd-save-");
        }

        using (staging)
        {
            var target = Path.Combine(staging.Path, Path.GetFileName(destination));
            var length = await writeStage(target).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
            verifySource?.Invoke();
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

            return length;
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

    public Task<long> WriteCatalogAsync(string formatId, string destinationPath,
        ICatalog catalog, CancellationToken cancellationToken = default) =>
        WriteCatalogAsync(formatId, destinationPath, catalog, BeginWriteProtection, cancellationToken);

    public Task<long> WriteCatalogPartAsync(string formatId, string destinationPath,
        ICatalog catalog, string? snapshotPassword, CancellationToken cancellationToken = default) =>
        WriteCatalogAsync(formatId, destinationPath, catalog,
            () => EncryptedPropertyService.Instance.Begin(snapshotPassword, secretPropertyNames, allowRead: false),
            cancellationToken);

    private async Task<long> WriteCatalogAsync(string formatId, string destinationPath,
        ICatalog catalog,
        Func<EncryptedPropertyService.Operation> beginProtection, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var provider = GetWriterForFormat(formatId, Path.GetFileName(destinationPath));
        logger?.LogDebug("Writing catalog format {FormatId} with provider {Provider}.",
            formatId, provider.GetType().FullName);
        using var protection = beginProtection();
        try
        {
            var protectedCatalog = new ProtectedCatalogRepository(catalog);
            var bytes = await provider.WriteAsync(destinationPath, protectedCatalog,
                cancellationToken).ConfigureAwait(false);
            logger?.LogDebug("Catalog format {FormatId} write completed.", formatId);
            return bytes;
        }
        catch (Exception exception)
        {
            ReportWriteFailure(provider, exception);
            throw;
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

    private void ReportWriteFailure(IFileWriterCapability provider, Exception exception)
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
    public IFileWriterCapability GetWriterForFormat(string formatId, string? fileName = null)
    {
        var writers = fileFormatProviders.OfType<IFileWriterCapability>();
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

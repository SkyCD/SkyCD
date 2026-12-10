using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.FileFormats;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.App.PluginHost;

public sealed partial class CatalogSaveHostApi
{
    private readonly ConditionalWeakTable<CatalogSnapshotReader.Capture, ExportContext> exportContexts = new();

    private FileFormatManager? fileFormats;

    public SkyCD.SDK.Services.IFileFormatService FileFormats => LazyInitializer.EnsureInitialized(ref fileFormats, () =>
        new FileFormatManager(formats, () => openCatalog.Path, AssessDataLossAsync, WriteCatalogPartAsync));

    private async Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string formatId,
        IReadOnlyList<(string FileName, IAsyncEnumerable<CatalogRecord> Records)> parts,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (parts.Count == 0)
        {
            return [];
        }

        CatalogSnapshotReader.Capture? capture = null;
        var entries = new List<IReadOnlyList<CatalogEntry>>(parts.Count);
        foreach (var part in parts)
        {
            var selected = await CollectPartAsync(formatId, part.Records, capture, cancellationToken).ConfigureAwait(false);
            capture = selected.Capture;
            entries.Add(selected.Entries);
        }

        return exportContexts.GetValue(capture!, owner => CaptureExportContext(owner, cancellationToken))
            .AssessDataLoss(formatId, parts[0].FileName, entries, cancellationToken);
    }

    private async Task<long> WriteCatalogPartAsync(string formatId, string fileName, IAsyncEnumerable<CatalogRecord> records,
        string destinationPath, CancellationToken cancellationToken = default)
    {
        var part = await CollectPartAsync(formatId, records, null, cancellationToken).ConfigureAwait(false);
        var target = new FileStream(destinationPath, CreateOutputOptions());
        try
        {
            await using (target.ConfigureAwait(false))
            {
                return await WritePartAsync(part, formatId, fileName, target, cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            try { File.Delete(destinationPath); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }

            throw;
        }
    }

    private static FileStreamOptions CreateOutputOptions()
    {
        var result = new FileStreamOptions { Access = FileAccess.Write, Mode = FileMode.CreateNew, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows())
        {
            result.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return result;
    }

    private async Task<long> WritePartAsync((CatalogSnapshotReader.Capture Capture, IReadOnlyList<CatalogEntry> Entries) part,
        string formatId, string fileName, Stream target, CancellationToken cancellationToken)
    {
        var context = exportContexts.GetValue(part.Capture, owner => CaptureExportContext(owner, cancellationToken));
        await context.WriteAsync(formatId, fileName, part.Entries, target, cancellationToken).ConfigureAwait(false);
        await target.FlushAsync(cancellationToken).ConfigureAwait(false);
        return target.Length;
    }

    private async Task<(CatalogSnapshotReader.Capture Capture, IReadOnlyList<CatalogEntry> Entries)> CollectPartAsync(
        string formatId, IAsyncEnumerable<CatalogRecord> records, CatalogSnapshotReader.Capture? expectedCapture,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entries = new List<CatalogEntry>();
        ExportContext? context = null;
        await foreach (var record in records.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var capture = CatalogSnapshotReader.GetCapture(record) ?? throw new CatalogSaveSourceChangedException();
            expectedCapture ??= capture;
            if (!ReferenceEquals(expectedCapture, capture))
            {
                throw new CatalogSaveSourceChangedException();
            }

            context ??= exportContexts.GetValue(capture, owner => CaptureExportContext(owner, cancellationToken));
            if (context.SelectEntry(formatId, record) is { } entry)
            {
                entries.Add(entry);
            }
        }

        return (context is null ? throw new CatalogSaveSourceChangedException() : expectedCapture!, entries);
    }

    private ExportContext CaptureExportContext(CatalogSnapshotReader.Capture capture, CancellationToken cancellationToken)
    {
        return DatabaseGate.Run(capture.Repository.Collection.Database, () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrentCapture(capture))
            {
                throw new CatalogSaveSourceChangedException();
            }

            var secretNames = GetCatalogSecretPropertyNames(pluginManager());
            var scope = CaptureScope(capture.Documents);
            var password = CatalogPropertyProtection.CatalogPassword ?? CatalogPropertyProtection.DefaultPassword;
            if (!IsCurrentCapture(capture))
            {
                throw new CatalogSaveSourceChangedException();
            }

            return new ExportContext(this, scope, password, secretNames);
        });
    }

    private bool IsCurrentCapture(CatalogSnapshotReader.Capture capture) =>
        capture.Generation == openCatalog.Generation && ReferenceEquals(capture.Repository, openCatalog.Repository);

    internal static IReadOnlySet<string> GetCatalogSecretPropertyNames(PluginManager manager) =>
        manager.Plugins.SelectMany(plugin => plugin.Capabilities).OfType<IHasSecretProperties>()
            .SelectMany(plugin => plugin.SecretPropertiesNames).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private sealed class ExportContext
    {
        private readonly CatalogSaveHostApi host;
        private readonly CatalogScopeSnapshot scope;
        private readonly IReadOnlyDictionary<string, CatalogDocument> sourceIndex;
        private readonly CatalogEntry? libraryRoot;
        private static readonly IReadOnlyDictionary<string, string> EmptyProperties = new Dictionary<string, string>();
        private readonly IReadOnlySet<string> secretNames;
        private readonly string? password;

        public ExportContext(CatalogSaveHostApi host, CatalogScopeSnapshot scope,
            string? password, IReadOnlySet<string> secretNames)
        {
            this.host = host;
            this.scope = scope;
            this.password = password;
            sourceIndex = scope.SourceIndex ?? throw new CatalogSaveSourceChangedException();
            this.secretNames = secretNames;
            if (sourceIndex.TryGetValue("library", out var library) &&
                library is { ParentId: null, Type: CatalogDocumentType.Folder })
            {
                libraryRoot = new CatalogEntry(library.Id, library.Name,
                    CatalogEntryProjection.BuildPath(library, sourceIndex), null, CatalogEntryKind.Folder,
                    library.Size, EmptyProperties);
            }
        }

        public IReadOnlyList<FileFormatDataLossItem> AssessDataLoss(string formatId, string fileName,
            IReadOnlyList<IReadOnlyList<CatalogEntry>> selected, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var written = selected.SelectMany(entries => entries).DistinctBy(entry => entry.Id, StringComparer.Ordinal).ToArray();
            var losses = AssessSelection(formatId, fileName, written).ToList();
            if (GetOmittedLibrary(formatId) is { } library)
            {
                var fullLosses = AssessSelection(formatId, fileName, [library, .. written]).ToList();
                var writtenLossIndex = fullLosses.FindIndex(IsLegacyWrittenEntryLoss);
                if (writtenLossIndex >= 0)
                {
                    fullLosses.RemoveAll(IsLegacyWrittenEntryLoss);
                    fullLosses.InsertRange(writtenLossIndex, losses.Where(IsLegacyWrittenEntryLoss));
                }

                losses = fullLosses;
            }

            var exact = host.AssessPlannedPartLossesWithExactSizes(formatId, selected, scope, cancellationToken);
            if (exact is { } assessed)
            {
                if (assessed.HasExactSizes)
                {
                    losses.RemoveAll(item => item.Category == FileFormatDataLossCategories.Entries &&
                        IsLegacyWrittenEntrySizeLoss(item.Name));
                }

                losses.AddRange(assessed.Losses);
            }

            return losses;
        }

        private IReadOnlyList<FileFormatDataLossItem> AssessSelection(string formatId, string fileName,
            IReadOnlyList<CatalogEntry> entries) =>
            host.AssessDocumentLoss(formatId, fileName, ResolveDocuments(entries, sourceIndex).Select(document =>
                document.WithProperties(new PropertiesCollection(document.Properties.ToDictionary(
                    property => property.Key,
                    property => IsProtected(property.Key, property.Value, secretNames) ? "•••" : property.Value,
                    StringComparer.Ordinal)))).ToArray(), scope, scope.Formats);

        private static bool IsProtected(string key, object? value, IReadOnlySet<string> secretNames) =>
            secretNames.Contains(key) || InternetSourceRefreshSettings.IsCredentialStorageProperty(key) ||
            CatalogPropertyProtection.IsEncrypted(value);

        public Task WriteAsync(string formatId, string fileName, IReadOnlyList<CatalogEntry> entries, Stream destination,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var documents = ResolveDocuments(entries, sourceIndex);
            return scope.Formats.WriteCatalogPartAsync(new FileFormatWriteRequest
            {
                FormatId = formatId,
                FileName = fileName,
                Target = destination,
                Payload = host.BuildPayload(scope.Formats, formatId, fileName, documents, entries, scope, sourceIndex),
                CatalogScopeItems = scope,
                PreserveInputOrder = true
            }, password, cancellationToken);
        }

        private static bool IsLegacyWrittenEntryLoss(FileFormatDataLossItem item) =>
            item.Category == FileFormatDataLossCategories.Entries &&
            (item.Name is FileFormatDataLossFields.LegacyReservedPathSyntax or "Entry names changed by legacy path syntax" ||
                IsLegacyWrittenEntrySizeLoss(item.Name));

        private static bool IsLegacyWrittenEntrySizeLoss(string name) =>
            name is FileFormatDataLossFields.LegacyDirectorySizes or FileFormatDataLossFields.SizePrecision
                or "Stored folder sizes" or "Size precision";

        private CatalogEntry? GetOmittedLibrary(string formatId) =>
            LegacyPathCaseCollisions.SupportsFormat(formatId) ? libraryRoot : null;

        public CatalogEntry? SelectEntry(string formatId, CatalogRecord record)
        {
            var library = GetOmittedLibrary(formatId);
            if (record.Id == library?.Id)
            {
                return null;
            }

            var path = record.Path!;
            if (library is not null)
            {
                var parent = record.ParentId;
                for (var depth = 0; depth < 256 && parent is not null &&
                    sourceIndex.TryGetValue(parent, out var document); depth++)
                {
                    if (document.Id == library.Id)
                    {
                        path = path[library.Path.Length..];
                        break;
                    }

                    parent = document.ParentId;
                }
            }

            return new CatalogEntry(record.Id, record.Name, path, record.ParentId,
                record.Kind == CatalogRecordKind.Folder ? CatalogEntryKind.Folder : CatalogEntryKind.Other,
                record.Size, EmptyProperties);
        }
    }
}

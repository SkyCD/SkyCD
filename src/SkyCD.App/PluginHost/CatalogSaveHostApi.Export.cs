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

    private async Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string formatId, string fileName,
        IAsyncEnumerable<CatalogRecord> records, CancellationToken cancellationToken)
    {
        var part = await CollectPartAsync(formatId, records, null, cancellationToken).ConfigureAwait(false);
        var context = exportContexts.GetValue(part.Capture, owner => CaptureExportContext(owner, cancellationToken));
        return await context.AssessDataLossAsync(formatId, fileName, part.Entries, cancellationToken).ConfigureAwait(false);
    }

    private async Task<long> WriteCatalogPartAsync(string formatId, string fileName, IAsyncEnumerable<CatalogRecord> records,
        string destinationPath, CancellationToken cancellationToken = default)
    {
        var part = await CollectPartAsync(formatId, records, null, cancellationToken).ConfigureAwait(false);
        var context = exportContexts.GetValue(part.Capture, owner => CaptureExportContext(owner, cancellationToken));
        return await context.WriteAsync(formatId, fileName, part.Entries, destinationPath, cancellationToken)
            .ConfigureAwait(false);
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
            sourceIndex = scope.SourceIndex;
            this.secretNames = secretNames;
            if (sourceIndex.TryGetValue("library", out var library) &&
                library is { ParentId: null, Type: CatalogDocumentType.Folder })
            {
                libraryRoot = new CatalogEntry(library.Id, library.Name,
                    CatalogEntryProjection.BuildPath(library, sourceIndex), null, CatalogEntryKind.Folder,
                    library.Size, EmptyProperties);
            }
        }

        public async Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string formatId, string fileName,
            IReadOnlyList<CatalogEntry> selected, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var losses = (await AssessSelectionAsync(formatId, fileName, selected, cancellationToken)
                .ConfigureAwait(false)).ToList();
            var exact = host.AssessPlannedPartLossesWithExactSizes(formatId, [selected], scope, cancellationToken);
            if (exact is { } assessed)
            {
                if (assessed.HasExactSizes)
                {
                    losses.RemoveAll(item => item.Category == FileFormatDataLossCategories.Entries &&
                        IsLegacyWrittenEntrySizeLoss(item.Name));
                }

                losses.AddRange(assessed.Losses);
            }

            if (GetOmittedLibrary(formatId) is { } library)
            {
                var libraryLoss = await AssessSelectionAsync(formatId, fileName, [library], cancellationToken)
                    .ConfigureAwait(false);
                losses.AddRange(libraryLoss.Where(item => item.Category == FileFormatDataLossCategories.Entries &&
                        !IsLegacyWrittenEntrySizeLoss(item.Name) &&
                        item.Name is not FileFormatDataLossFields.LegacyReservedPathSyntax and
                            not "Entry names changed by legacy path syntax")
                    .Select(item => item with { Category = library.Name }));
            }

            return losses;
        }

        private Task<IReadOnlyList<FileFormatDataLossItem>> AssessSelectionAsync(string formatId, string fileName,
            IReadOnlyList<CatalogEntry> entries, CancellationToken cancellationToken) =>
            host.AssessDocumentLossAsync(formatId, fileName, ResolveDocuments(entries, sourceIndex).Select(document =>
                document.WithProperties(new PropertiesCollection(document.Properties.ToDictionary(
                    property => property.Key,
                    property => IsProtected(property.Key, property.Value, secretNames) ? "•••" : property.Value,
                    StringComparer.Ordinal)))).ToArray(), scope, cancellationToken);

        private static bool IsProtected(string key, object? value, IReadOnlySet<string> secretNames) =>
            secretNames.Contains(key) || InternetSourceRefreshSettings.IsCredentialStorageProperty(key) ||
            CatalogPropertyProtection.IsEncrypted(value);

        public async Task<long> WriteAsync(string formatId, string fileName, IReadOnlyList<CatalogEntry> entries,
            string destination, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var documents = ResolveDocuments(entries, sourceIndex);
            var preserveExactProperties = CatalogWritePreparation.SupportsExactProperties(scope.Formats, formatId, fileName);
            var rows = CatalogSaveSnapshot.BuildStandaloneRows(formatId, documents, entries, sourceIndex, preserveExactProperties);
            var locations = scope.Locations;
            var output = CatalogWritePreparation.BuildOutput(formatId, documents, rows,
                scope.Tags, locations.Count > 0 ? locations : null);
            var path = Path.GetFullPath(destination);
            var stagingPath = Path.Combine(Path.GetDirectoryName(path)!, $".skycd-part-{Guid.NewGuid():N}");
            var staging = OperatingSystem.IsWindows() ? Directory.CreateDirectory(stagingPath) :
                Directory.CreateDirectory(stagingPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            try
            {
                var stagePath = Path.Combine(staging.FullName, Path.GetFileName(fileName));
                var length = await scope.Formats.WriteCatalogPartAsync(formatId, stagePath,
                    output.Records.ToAsyncEnumerable(), output.Metadata, password, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(stagePath, path, overwrite: false);
                return length;
            }
            finally
            {
                try { staging.Delete(recursive: true); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
        }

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

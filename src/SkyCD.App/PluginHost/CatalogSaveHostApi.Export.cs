using SkyCD.Core.Catalog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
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
        var part = await CollectPartAsync(records, null, cancellationToken).ConfigureAwait(false);
        var context = exportContexts.GetValue(part.Capture, owner => CaptureExportContext(owner, cancellationToken));
        return await context.AssessDataLossAsync(formatId, fileName, part.Entries, cancellationToken).ConfigureAwait(false);
    }

    private async Task<long> WriteCatalogPartAsync(string formatId, string fileName, IAsyncEnumerable<CatalogRecord> records,
        string destinationPath, CancellationToken cancellationToken = default)
    {
        var part = await CollectPartAsync(records, null, cancellationToken).ConfigureAwait(false);
        var context = exportContexts.GetValue(part.Capture, owner => CaptureExportContext(owner, cancellationToken));
        return await context.WriteAsync(formatId, fileName, part.Entries, destinationPath, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<(CatalogSnapshotReader.Capture Capture, IReadOnlyList<CatalogEntry> Entries)> CollectPartAsync(
        IAsyncEnumerable<CatalogRecord> records, CatalogSnapshotReader.Capture? expectedCapture,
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
            entries.Add(context.SelectEntry(record));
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

            return new ExportContext(scope, password, secretNames);
        });
    }

    private bool IsCurrentCapture(CatalogSnapshotReader.Capture capture) =>
        capture.Generation == openCatalog.Generation && ReferenceEquals(capture.Repository, openCatalog.Repository);

    internal static IReadOnlySet<string> GetCatalogSecretPropertyNames(PluginManager manager) =>
        manager.Plugins.SelectMany(plugin => plugin.Capabilities).OfType<IHasSecretProperties>()
            .SelectMany(plugin => plugin.SecretPropertiesNames).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private sealed class ExportContext
    {
        private readonly CatalogScopeSnapshot scope;
        private readonly IReadOnlyDictionary<string, CatalogDocument> sourceIndex;
        private static readonly IReadOnlyDictionary<string, string> EmptyProperties = new Dictionary<string, string>();
        private readonly IReadOnlySet<string> secretNames;
        private readonly string? password;

        public ExportContext(CatalogScopeSnapshot scope,
            string? password, IReadOnlySet<string> secretNames)
        {
            this.scope = scope;
            this.password = password;
            sourceIndex = scope.SourceIndex;
            this.secretNames = secretNames;
        }

        public Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string formatId, string fileName,
            IReadOnlyList<CatalogEntry> selected, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var output = BuildOutput(selected, out var hierarchyLoss);
            var records = output.Records.Select(record => record with
            {
                Properties = record.Properties.ToDictionary(
                    property => property.Key,
                    property => IsProtected(property.Key, property.Value, secretNames) ? "•••" : property.Value,
                    StringComparer.Ordinal)
            });
            IReadOnlyList<FileFormatDataLossItem> losses = hierarchyLoss is null ? scope : [.. scope, hierarchyLoss];
            return scope.Formats.AssessDataLossAsync(formatId, fileName, records.ToAsyncEnumerable(), losses,
                cancellationToken, requireSuccessfulAssessment: true);
        }

        private static bool IsProtected(string key, object? value, IReadOnlySet<string> secretNames) =>
            secretNames.Contains(key) || InternetSourceRefreshSettings.IsCredentialStorageProperty(key) ||
            CatalogPropertyProtection.IsEncrypted(value);

        private CatalogFileOutput BuildOutput(IReadOnlyList<CatalogEntry> entries,
            out FileFormatDataLossItem? hierarchyLoss)
        {
            var documents = ResolveDocuments(entries, sourceIndex);
            var rows = CatalogSaveSnapshot.BuildStandaloneRows(documents, out hierarchyLoss);
            return CatalogWritePreparation.BuildOutput(documents, rows,
                scope.Tags, scope.Locations.Count > 0 ? scope.Locations : null);
        }

        public async Task<long> WriteAsync(string formatId, string fileName, IReadOnlyList<CatalogEntry> entries,
            string destination, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var output = BuildOutput(entries, out _);
            var path = Path.GetFullPath(destination);
            var stagingPath = Path.Combine(Path.GetDirectoryName(path)!, $".skycd-part-{Guid.NewGuid():N}");
            var staging = OperatingSystem.IsWindows() ? Directory.CreateDirectory(stagingPath) :
                Directory.CreateDirectory(stagingPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            try
            {
                var stagePath = Path.Combine(staging.FullName, Path.GetFileName(fileName));
                var length = await scope.Formats.WriteCatalogPartAsync(formatId, stagePath,
                    output.Records.ToAsyncEnumerable(), output.Metadata, password, cancellationToken)
                    .ConfigureAwait(false);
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

        public CatalogEntry SelectEntry(CatalogRecord record)
        {
            var path = record.Path!;
            return new CatalogEntry(record.Id, record.Name, path, record.ParentId,
                record.Kind == CatalogRecordKind.Folder ? CatalogEntryKind.Folder : CatalogEntryKind.Other,
                record.Size, EmptyProperties);
        }
    }
}

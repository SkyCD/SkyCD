using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Managers;

public sealed partial class FileFormatManager : IFileFormatService
{
    private readonly Func<FileFormatManager>? resolveCurrentFormats;
    private readonly Func<string?>? resolveCatalogPath;
    private readonly Func<string, IReadOnlyList<(string FileName, IAsyncEnumerable<CatalogRecord> Records)>,
        CancellationToken, Task<IReadOnlyList<FileFormatDataLossItem>>>? assessCatalogParts;
    private readonly Func<string, string, IAsyncEnumerable<CatalogRecord>, string, CancellationToken, Task<long>>? writeCatalogPart;

    public FileFormatManager(Func<FileFormatManager> resolveCurrentFormats, Func<string?> resolveCatalogPath,
        Func<string, IReadOnlyList<(string FileName, IAsyncEnumerable<CatalogRecord> Records)>,
            CancellationToken, Task<IReadOnlyList<FileFormatDataLossItem>>> assessCatalogParts,
        Func<string, string, IAsyncEnumerable<CatalogRecord>, string, CancellationToken, Task<long>> writeCatalogPart)
        : this([])
    {
        this.resolveCurrentFormats = resolveCurrentFormats;
        this.resolveCatalogPath = resolveCatalogPath;
        this.assessCatalogParts = assessCatalogParts;
        this.writeCatalogPart = writeCatalogPart;
    }

    private FileFormatManager CurrentFormats => resolveCurrentFormats?.Invoke() ?? this;

    IReadOnlyList<FileFormatDescriptor> IFileFormatService.ReadableFormats => CurrentFormats.GetReadableFormats();

    IReadOnlyList<FileFormatDescriptor> IFileFormatService.WritableFormats => CurrentFormats.GetWritableFormats();

    IReadOnlyList<FileFormatDescriptor> IFileFormatService.ExportOnlyFormats => CurrentFormats.GetExportFormats();

    string? IFileFormatService.DefaultWritingFormatId => CurrentFormats.GetDefaultWritingFormatId(resolveCatalogPath?.Invoke());

    string? IFileFormatService.DefaultExportFormatId => CurrentFormats.GetDefaultExportFormatId(resolveCatalogPath?.Invoke());

    IFileReader IFileFormatService.GetReader(string fileName)
    {
        var path = Path.GetFullPath(fileName);
        var manager = CurrentFormats;
        return new SelectedReader(manager, manager.GetReaderFor(path, contentStream: null), path);
    }

    private sealed class SelectedReader(FileFormatManager manager, IFileFormatPluginCapability reader, string path)
        : IFileReader
    {
        public FileFormatDescriptor SupportedFormat => reader.SupportedFormat;

        public async Task<FileFormatReadResult> ReadAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var source = Directory.Exists(path)
                ? Stream.Null
                : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
            return await manager.ReadAsync(reader, new FileFormatReadRequest
            {
                FormatId = SupportedFormat.FormatId,
                FileName = Path.GetFileName(path),
                SourcePath = path,
                Source = source
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    IFileWriter IFileFormatService.GetWriter(string formatId)
    {
        var capability = CurrentFormats.GetWriterForFormat(formatId);
        if (assessCatalogParts is null || writeCatalogPart is null)
        {
            throw new InvalidOperationException("Catalog parts require an active catalog host.");
        }

        return new SelectedWriter(capability.SupportedFormat, assessCatalogParts, writeCatalogPart);
    }

    private sealed class SelectedWriter(FileFormatDescriptor supportedFormat,
        Func<string, IReadOnlyList<(string FileName, IAsyncEnumerable<CatalogRecord> Records)>,
            CancellationToken, Task<IReadOnlyList<FileFormatDataLossItem>>> assess,
        Func<string, string, IAsyncEnumerable<CatalogRecord>, string, CancellationToken, Task<long>> write)
        : IFileWriter
    {
        public FileFormatDescriptor SupportedFormat => supportedFormat;

        public Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(
            IReadOnlyList<(string FileName, IAsyncEnumerable<CatalogRecord> Records)> parts,
            CancellationToken cancellationToken) => assess(supportedFormat.FormatId, parts, cancellationToken);

        public Task<long> WriteAsync(string fileName, IAsyncEnumerable<CatalogRecord> records, string destinationPath,
            CancellationToken cancellationToken) =>
            write(supportedFormat.FormatId, fileName, records, destinationPath, cancellationToken);
    }
}

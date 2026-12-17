using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Managers;

public sealed partial class FileFormatManager : IFileFormatService
{
    private static async Task<IReadOnlyList<FileFormatDataLossItem>> AssessEntryLossAsync(IFileWriter writer,
        string fileName, ICatalogReadRepository catalog, CancellationToken cancellationToken) =>
        (await writer.AssessDataLossAsync(fileName, catalog, cancellationToken).ConfigureAwait(false))
        .Where(item => item.AffectedCount > 0).ToArray();

    private readonly Func<FileFormatManager>? resolveCurrentFormats;
    private readonly Func<string?>? resolveCatalogPath;
    private readonly Func<string, string, ICatalogReadRepository,
        CancellationToken, Task<IReadOnlyList<FileFormatDataLossItem>>>? assessCatalogParts;
    private readonly Func<string, string, ICatalogReadRepository, string, IReadOnlyDictionary<string, object?>?, CancellationToken, Task<long>>? writeCatalogPart;

    public FileFormatManager(Func<FileFormatManager> resolveCurrentFormats, Func<string?> resolveCatalogPath,
        Func<string, string, ICatalogReadRepository,
            CancellationToken, Task<IReadOnlyList<FileFormatDataLossItem>>> assessCatalogParts,
        Func<string, string, ICatalogReadRepository, string, IReadOnlyDictionary<string, object?>?, CancellationToken, Task<long>> writeCatalogPart)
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

    string? IFileFormatService.CurrentCatalogFilePath => resolveCatalogPath?.Invoke();

    string? IFileFormatService.DefaultWritingFormatId => CurrentFormats.GetDefaultWritingFormatId(resolveCatalogPath?.Invoke());

    string? IFileFormatService.DefaultExportFormatId => CurrentFormats.GetDefaultExportFormatId(resolveCatalogPath?.Invoke());

    IFileReader IFileFormatService.GetReader(string fileName)
    {
        var path = Path.GetFullPath(fileName);
        var manager = CurrentFormats;
        return new SelectedReader(manager, manager.GetReaderFor(path));
    }

    private sealed class SelectedReader(FileFormatManager manager, IFileReader reader) : IFileReader
    {
        public FileFormatDescriptor SupportedFormat => reader.SupportedFormat;

        public FileReadResult
            ReadAsync(string sourcePath, CancellationToken cancellationToken) =>
            manager.ReadCatalog(reader, sourcePath, cancellationToken);
    }

    IFileWriter IFileFormatService.GetWriter(string formatId)
    {
        var manager = CurrentFormats;
        var capability = manager.GetWriterForFormat(formatId);
        var selectedFormatId = capability.SupportedFormat.FormatId;
        Task<IReadOnlyList<FileFormatDataLossItem>> Assess(string fileName, ICatalogReadRepository catalog,
            CancellationToken token) =>
            assessCatalogParts is null ? AssessEntryLossAsync(capability, fileName, catalog, token) :
                assessCatalogParts(selectedFormatId, fileName, catalog, token);

        Task<long> Write(string destination, ICatalogReadRepository catalog,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken token) =>
            writeCatalogPart is null ? manager.WriteCatalogAsync(selectedFormatId, destination, catalog, metadata, token) :
                writeCatalogPart(selectedFormatId, Path.GetFileName(destination), catalog, destination, metadata, token);

        return capability is IFileExporter
            ? new SelectedExporter(capability.SupportedFormat, Assess, Write)
            : new SelectedWriter(capability.SupportedFormat, Assess, Write);
    }

    private class SelectedWriter(FileFormatDescriptor supportedFormat,
        Func<string, ICatalogReadRepository,
            CancellationToken, Task<IReadOnlyList<FileFormatDataLossItem>>> assess,
        Func<string, ICatalogReadRepository, IReadOnlyDictionary<string, object?>?,
            CancellationToken, Task<long>> write) : IFileWriter
    {
        public FileFormatDescriptor SupportedFormat => supportedFormat;

        public Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
            ICatalogReadRepository catalog, CancellationToken cancellationToken) =>
            assess(fileName, catalog, cancellationToken);

        public Task<long> WriteAsync(string destinationPath, ICatalogReadRepository catalog,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken cancellationToken) =>
            write(destinationPath, catalog, metadata, cancellationToken);
    }

    private sealed class SelectedExporter(FileFormatDescriptor supportedFormat,
        Func<string, ICatalogReadRepository,
            CancellationToken, Task<IReadOnlyList<FileFormatDataLossItem>>> assess,
        Func<string, ICatalogReadRepository, IReadOnlyDictionary<string, object?>?,
            CancellationToken, Task<long>> write)
        : SelectedWriter(supportedFormat, assess, write), IFileExporter;
}

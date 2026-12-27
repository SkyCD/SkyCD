using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.SDK.Database.Catalog;

namespace SkyCD.Core.Plugins.Runtime.FileFormats;

public sealed partial class FileFormatManager : IFileFormatService
{
    private static Task<FileFormatDataLossCollection> AssessEntryLossAsync(IFileWriterCapability writer,
        string fileName, ICatalog catalog, CancellationToken cancellationToken) =>
        writer.AssessDataLossAsync(fileName, catalog, cancellationToken);

    private readonly Func<FileFormatManager>? resolveCurrentFormats;
    private readonly Func<string?>? resolveCatalogPath;
    private readonly Func<string, string, ICatalog,
        CancellationToken, Task<FileFormatDataLossCollection>>? assessCatalogParts;
    private readonly Func<string, string, ICatalog, string, CancellationToken, Task<long>>? writeCatalogPart;

    public FileFormatManager(Func<FileFormatManager> resolveCurrentFormats, Func<string?> resolveCatalogPath,
        Func<string, string, ICatalog,
            CancellationToken, Task<FileFormatDataLossCollection>> assessCatalogParts,
        Func<string, string, ICatalog, string, CancellationToken, Task<long>> writeCatalogPart)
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

    IFileReaderCapability IFileFormatService.GetReader(string fileName)
    {
        var path = Path.GetFullPath(fileName);
        var manager = CurrentFormats;
        return new SelectedReader(manager, manager.GetReaderFor(path));
    }

    private sealed class SelectedReader(FileFormatManager manager, IFileReaderCapability reader) : IFileReaderCapability
    {
        public FileFormatDescriptor SupportedFormat => reader.SupportedFormat;

        public Task ReadAsync(string sourcePath, ICatalog catalog, CancellationToken cancellationToken) =>
            manager.ReadCatalog(reader, sourcePath, catalog, cancellationToken);
    }

    IFileWriterCapability IFileFormatService.GetWriter(string formatId)
    {
        var manager = CurrentFormats;
        var capability = manager.GetWriterForFormat(formatId);
        var selectedFormatId = capability.SupportedFormat.FormatId;
        Task<FileFormatDataLossCollection> Assess(string fileName, ICatalog catalog,
            CancellationToken token) =>
            assessCatalogParts is null ? AssessEntryLossAsync(capability, fileName, catalog, token) :
                assessCatalogParts(selectedFormatId, fileName, catalog, token);

        Task<long> Write(string destination, ICatalog catalog, CancellationToken token) =>
            writeCatalogPart is null ? manager.WriteCatalogAsync(selectedFormatId, destination, catalog, token) :
                writeCatalogPart(selectedFormatId, Path.GetFileName(destination), catalog, destination, token);

        return capability is IFileExporterCapability
            ? new SelectedExporter(capability.SupportedFormat, Assess, Write)
            : new SelectedWriter(capability.SupportedFormat, Assess, Write);
    }

    private class SelectedWriter(FileFormatDescriptor supportedFormat,
        Func<string, ICatalog, CancellationToken, Task<FileFormatDataLossCollection>> assess,
        Func<string, ICatalog, CancellationToken, Task<long>> write) : IFileWriterCapability
    {
        public FileFormatDescriptor SupportedFormat => supportedFormat;

        public Task<FileFormatDataLossCollection> AssessDataLossAsync(string fileName,
            ICatalog catalog, CancellationToken cancellationToken = default) =>
            assess(fileName, catalog, cancellationToken);

        public Task<long> WriteAsync(string destinationPath, ICatalog catalog,
            CancellationToken cancellationToken) =>
            write(destinationPath, catalog, cancellationToken);
    }

    private sealed class SelectedExporter(FileFormatDescriptor supportedFormat,
        Func<string, ICatalog, CancellationToken, Task<FileFormatDataLossCollection>> assess,
        Func<string, ICatalog, CancellationToken, Task<long>> write)
        : SelectedWriter(supportedFormat, assess, write), IFileExporterCapability;
}

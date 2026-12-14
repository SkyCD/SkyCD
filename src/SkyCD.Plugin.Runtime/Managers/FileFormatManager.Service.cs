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
        string fileName, IAsyncEnumerable<CatalogRecord> records, CancellationToken cancellationToken) =>
        (await writer.AssessDataLossAsync(fileName, records, cancellationToken).ConfigureAwait(false))
        .Where(item => item.AffectedCount > 0).ToArray();

    private readonly Func<FileFormatManager>? resolveCurrentFormats;
    private readonly Func<string?>? resolveCatalogPath;
    private readonly Func<string, string, IAsyncEnumerable<CatalogRecord>,
        CancellationToken, Task<IReadOnlyList<FileFormatDataLossItem>>>? assessCatalogParts;
    private readonly Func<string, string, IAsyncEnumerable<CatalogRecord>, string, CancellationToken, Task<long>>? writeCatalogPart;

    private readonly Func<string, string, IAsyncEnumerable<CatalogRecord>, CancellationToken,
        Task<FileFormatSizeProjection?>>? projectCatalogPart;

    public FileFormatManager(Func<FileFormatManager> resolveCurrentFormats, Func<string?> resolveCatalogPath,
        Func<string, string, IAsyncEnumerable<CatalogRecord>,
            CancellationToken, Task<IReadOnlyList<FileFormatDataLossItem>>> assessCatalogParts,
        Func<string, string, IAsyncEnumerable<CatalogRecord>, string, CancellationToken, Task<long>> writeCatalogPart,
        Func<string, string, IAsyncEnumerable<CatalogRecord>, CancellationToken, Task<FileFormatSizeProjection?>> projectCatalogPart)
        : this([])
    {
        this.resolveCurrentFormats = resolveCurrentFormats;
        this.resolveCatalogPath = resolveCatalogPath;
        this.assessCatalogParts = assessCatalogParts;
        this.writeCatalogPart = writeCatalogPart;
        this.projectCatalogPart = projectCatalogPart;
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
        Task<IReadOnlyList<FileFormatDataLossItem>> Assess(string fileName, IAsyncEnumerable<CatalogRecord> records,
            CancellationToken token) =>
            assessCatalogParts is null ? AssessEntryLossAsync(capability, fileName, records, token) :
                assessCatalogParts(selectedFormatId, fileName, records, token);

        Task<long> Write(string destination, IAsyncEnumerable<CatalogRecord> records,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken token) =>
            writeCatalogPart is null ? manager.WriteCatalogAsync(selectedFormatId, destination, records, metadata, token) :
                writeCatalogPart(selectedFormatId, Path.GetFileName(destination), records, destination, token);

        Task<FileFormatSizeProjection?> Project(string fileName, IAsyncEnumerable<CatalogRecord> records,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken token) =>
            projectCatalogPart is null
                ? manager.ProjectCatalogSizeAsync(selectedFormatId, fileName, records, metadata, manager.BeginWriteProtection, token)
                : projectCatalogPart(selectedFormatId, fileName, records, token);

        return capability is IFileExporter
            ? new SelectedExporter(capability.SupportedFormat, Assess, Write, Project)
            : new SelectedWriter(capability.SupportedFormat, Assess, Write, Project);
    }

    private class SelectedWriter(FileFormatDescriptor supportedFormat,
        Func<string, IAsyncEnumerable<CatalogRecord>,
            CancellationToken, Task<IReadOnlyList<FileFormatDataLossItem>>> assess,
        Func<string, IAsyncEnumerable<CatalogRecord>, IReadOnlyDictionary<string, object?>?,
            CancellationToken, Task<long>> write,
        Func<string, IAsyncEnumerable<CatalogRecord>, IReadOnlyDictionary<string, object?>?,
            CancellationToken, Task<FileFormatSizeProjection?>> project) : IFileWriter
    {
        public FileFormatDescriptor SupportedFormat => supportedFormat;

        public Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
            IAsyncEnumerable<CatalogRecord> records, CancellationToken cancellationToken) =>
            assess(fileName, records, cancellationToken);

        public Task<FileFormatSizeProjection?> ProjectSizeAsync(string fileName, IAsyncEnumerable<CatalogRecord> records,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken cancellationToken) =>
            project(fileName, records, metadata, cancellationToken);

        public Task<long> WriteAsync(string destinationPath, IAsyncEnumerable<CatalogRecord> records,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken cancellationToken) =>
            write(destinationPath, records, metadata, cancellationToken);
    }

    private sealed class SelectedExporter(FileFormatDescriptor supportedFormat,
        Func<string, IAsyncEnumerable<CatalogRecord>,
            CancellationToken, Task<IReadOnlyList<FileFormatDataLossItem>>> assess,
        Func<string, IAsyncEnumerable<CatalogRecord>, IReadOnlyDictionary<string, object?>?,
            CancellationToken, Task<long>> write,
        Func<string, IAsyncEnumerable<CatalogRecord>, IReadOnlyDictionary<string, object?>?,
            CancellationToken, Task<FileFormatSizeProjection?>> project)
        : SelectedWriter(supportedFormat, assess, write, project), IFileExporter;
}

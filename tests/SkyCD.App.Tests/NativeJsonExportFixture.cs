using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Catalog;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.FileFormat.Json.Export;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;

namespace SkyCD.App.Tests;

internal sealed class NativeJsonExportFixture : IFileExporter
{
    private readonly JsonCatalogPlugin writer = new(new TestTranslationRegistry());

    public FileFormatDescriptor SupportedFormat => writer.SupportedFormat with { DisplayName = "Fixture JSON export" };

    public Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
        IAsyncEnumerable<CatalogRecord> records, CancellationToken cancellationToken) =>
        ((IFileWriter)writer).AssessDataLossAsync(fileName, records, cancellationToken);

    public Task<long> WriteAsync(string destinationPath, IAsyncEnumerable<CatalogRecord> records,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken cancellationToken) =>
        writer.WriteAsync(destinationPath, records, metadata, cancellationToken);
}

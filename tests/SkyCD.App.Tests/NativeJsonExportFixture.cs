using SkyCD.SDK.Services;
using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Catalog;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Sample.CatalogFixture;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;

namespace SkyCD.App.Tests;

internal sealed class NativeJsonExportFixture : IFileExporter
{
    private readonly JsonWriterFixture writer = new();

    public FileFormatDescriptor SupportedFormat => writer.SupportedFormat with { DisplayName = "Fixture JSON export" };

    public Task<IReadOnlyList<FileFormatDataLossItem>> AssessDataLossAsync(string fileName,
        ICatalogReadRepository catalog, CancellationToken cancellationToken) =>
        ((IFileWriter)writer).AssessDataLossAsync(fileName, catalog, cancellationToken);

    public Task<long> WriteAsync(string destinationPath, ICatalogReadRepository catalog,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken cancellationToken) =>
        writer.WriteAsync(destinationPath, catalog, metadata, cancellationToken);
}

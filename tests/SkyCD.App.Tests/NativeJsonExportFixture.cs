using static SkyCD.App.Tests.DataLossFixture;
using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.SDK.Database.Catalog;

using System.Collections.Generic;

using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Sample.CatalogFixture;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.TestSupport;

namespace SkyCD.App.Tests;

internal sealed class NativeJsonExportFixture : IFileExporterCapability
{
    private readonly JsonWriterFixture writer = new();

    public FileFormatDescriptor SupportedFormat => writer.SupportedFormat with { DisplayName = "Fixture JSON export" };

    public Task<FileFormatDataLossCollection> AssessDataLossAsync(string fileName,
        ICatalog catalog, CancellationToken cancellationToken = default) =>
        writer.AssessDataLossAsync(fileName, catalog, cancellationToken);

    public Task<long> WriteAsync(string destinationPath, ICatalog catalog,
            CancellationToken cancellationToken) =>
        writer.WriteAsync(destinationPath, catalog, cancellationToken);
}

using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Plugin.FileFormat.Json;

public sealed class JsonCatalogExportPlugin : IFileFormatPluginCapability, IDataLossAwareFileFormatCapability
{
    private static readonly JsonCatalogPlugin Catalog = new();

    public FileFormatDescriptor SupportedFormat =>
        new("skycd-json-export", "SkyCD JSON catalog export", [".json"], ["application/json"],
            CanRead: false, CanWrite: true);

    public int ExactPropertyNamesVersion => Catalog.ExactPropertyNamesVersion;

    public bool PreservesCatalogScope => Catalog.PreservesCatalogScope;

    public FileFormatDataLossAssessment AssessDataLoss(FileFormatDataLossRequest request) =>
        Catalog.AssessDataLoss(request);

    public Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileFormatReadResult { Success = false, Error = "JSON is an export format." });

    public Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
        CancellationToken cancellationToken = default) => JsonCatalogPlugin.WriteCatalogAsync(request, cancellationToken);
}

using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.App.Tests;

internal sealed class NativeJsonExportFixture : IFileFormatPluginCapability
{
    public FileFormatDescriptor SupportedFormat => new("skycd-json", "Fixture JSON export",
        [".json"], ["application/json"], CanRead: false, CanWrite: true);

    public Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public async Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
        CancellationToken cancellationToken = default)
    {
        await JsonSerializer.SerializeAsync(request.Target,
            new { schemaVersion = "skycd.catalog.v1", payload = request.Payload },
            JsonSerializerOptions.Web, cancellationToken);
        return new FileFormatWriteResult { Success = true };
    }
}

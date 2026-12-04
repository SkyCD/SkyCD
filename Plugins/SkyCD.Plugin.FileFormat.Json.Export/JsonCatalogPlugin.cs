using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Plugin.FileFormat.Json.Export;

public sealed class JsonCatalogPlugin : IFileFormatPluginCapability, IDataLossAwareFileFormatCapability
{
    private const string SchemaVersion = "skycd.catalog.v1";
    public FileFormatDescriptor SupportedFormat =>
        new(
            FormatId: "skycd-json",
            DisplayName: "SkyCD JSON catalog export",
            Extensions: [".json"],
            MimeTypes: ["application/json"],
            CanRead: false,
            CanWrite: true);

    public int ExactPropertyNamesVersion => 1;

    public bool PreservesCatalogScope => false;

    public FileFormatDataLossAssessment AssessDataLoss(FileFormatDataLossRequest request) =>
        new(FileFormatDataLossAssessmentBuilder.AssessEntries(request, FileFormatEntryFieldSupport.All));

    public Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileFormatReadResult { Success = false, Error = "This format is export-only." });

    public async Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var envelope = new Dictionary<string, object?>
            {
                ["schemaVersion"] = SchemaVersion,
                ["payload"] = request.Payload
            };
            await JsonSerializer.SerializeAsync(
                request.Target,
                envelope,
                new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                },
                cancellationToken: cancellationToken);
            await request.Target.FlushAsync(cancellationToken);

            return new FileFormatWriteResult
            {
                Success = true
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new FileFormatWriteResult
            {
                Success = false,
                Error = exception.Message
            };
        }
    }
}

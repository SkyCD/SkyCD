using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.CatalogExport;
using SkyCD.SDK.Capabilities.FileFormats;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using SkyCD.Plugin.FileFormat.Yaml.Export.Models;

namespace SkyCD.Plugin.FileFormat.Yaml.Export;

public sealed class YamlCatalogPlugin : IFileFormatPluginCapability, IDataLossAwareFileFormatCapability
{
    public FileFormatDescriptor SupportedFormat =>
        new(
            FormatId: "skycd-yaml",
            DisplayName: "SkyCD YAML catalog export",
            Extensions: [".yaml", ".yml"],
            MimeTypes: ["application/yaml", "text/yaml"],
            CanRead: false,
            CanWrite: true);

    public bool PreservesCatalogScope => false;

    public FileFormatDataLossAssessment AssessDataLoss(FileFormatDataLossRequest request) =>
        new(FileFormatDataLossAssessmentBuilder.AssessEntries(request,
            FileFormatEntryFieldSupport.Id | FileFormatEntryFieldSupport.ParentId |
            FileFormatEntryFieldSupport.Kind | FileFormatEntryFieldSupport.Size));

    public Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileFormatReadResult { Success = false, Error = "This format is export-only." });

    public async Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var rows = request.Payload is JsonElement { ValueKind: JsonValueKind.Array } jsonRows
                ? jsonRows.Deserialize<List<Dictionary<string, object?>>>()
                : request.Payload as List<Dictionary<string, object?>>;
            if (rows is null)
            {
                throw new InvalidOperationException("YAML payload must be a list of row dictionaries.");
            }

            var serializedRows = CatalogExportRows.Prepare(rows, request.PreserveInputOrder)
                .Select(static row =>
                {
                    var fields = new SortedDictionary<string, string?>(StringComparer.Ordinal);
                    foreach (var (fieldName, value) in row.Fields())
                    {
                        fields[fieldName] = value;
                    }

                    return fields;
                })
                .ToList();

            var document = new
            {
                schemaVersion = CatalogExportSchema.Version,
                payload = serializedRows
            };

            var serializer = new SerializerBuilder()
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .WithEventEmitter(next => new LineBreakQuotingEmitter(next))
                .DisableAliases()
                .WithQuotingNecessaryStrings()
                .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
                .Build();

            var yaml = serializer.Serialize(document);
            await using var writer = new StreamWriter(request.Target, new UTF8Encoding(false), leaveOpen: true);
            await writer.WriteAsync(yaml.AsMemory(), cancellationToken);
            await writer.FlushAsync(cancellationToken);

            return new FileFormatWriteResult { Success = true };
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

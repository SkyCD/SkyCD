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
using Tomlyn;
using Tomlyn.Model;

namespace SkyCD.Plugin.FileFormat.Toml.Export;

public sealed class TomlCatalogPlugin : IFileFormatPluginCapability, IDataLossAwareFileFormatCapability
{
    private const string HierarchyStrategy = "adjacency-list";

    public FileFormatDescriptor SupportedFormat =>
        new(
            FormatId: "skycd-toml",
            DisplayName: "SkyCD TOML catalog export",
            Extensions: [".toml"],
            MimeTypes: ["application/toml"],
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
                throw new InvalidOperationException("TOML payload must be a list of row dictionaries.");
            }

            var table = new TomlTable
            {
                ["schema"] = new TomlTable
                {
                    ["version"] = CatalogExportSchema.Version,
                    ["hierarchy"] = HierarchyStrategy
                }
            };

            var array = new TomlTableArray();
            foreach (var row in CatalogExportRows.Prepare(rows, request.PreserveInputOrder))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var nodeTable = new TomlTable();
                foreach (var (fieldName, value) in row.Fields())
                {
                    if (value is not null)
                    {
                        nodeTable[fieldName] = value;
                    }
                }

                array.Add(nodeTable);
            }

            table["nodes"] = array;

            // Catalog values are emitted as basic strings. Tomlyn 2.11.1 rejects a literal U+FFFD
            // when parsing its own output, but accepts the equivalent Unicode escape.
            var text = TomlSerializer.Serialize(table).Replace("\uFFFD", "\\uFFFD", StringComparison.Ordinal);
            await using var writer = new StreamWriter(request.Target, new UTF8Encoding(false), leaveOpen: true);
            await writer.WriteAsync(text.AsMemory(), cancellationToken);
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

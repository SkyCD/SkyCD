using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using Tomlyn;
using Tomlyn.Model;

namespace SkyCD.Plugin.FileFormat.Toml;

public sealed class TomlCatalogPlugin : IFileFormatPluginCapability, IDataLossAwareFileFormatCapability
{
    private const string SchemaVersion = "skycd.catalog.v1";
    private const string HierarchyStrategy = "adjacency-list";

    public FileFormatDescriptor SupportedFormat =>
        new(
            FormatId: "skycd-toml",
            DisplayName: "SkyCD TOML",
            Extensions: [".toml"],
            MimeTypes: ["application/toml"],
            CanRead: true,
            CanWrite: true);

    public bool PreservesCatalogScope => false;

    public FileFormatDataLossAssessment AssessDataLoss(FileFormatDataLossRequest request) =>
        new(FileFormatDataLossAssessmentBuilder.AssessEntries(request,
            FileFormatEntryFieldSupport.Id | FileFormatEntryFieldSupport.ParentId |
            FileFormatEntryFieldSupport.Kind | FileFormatEntryFieldSupport.Size));

    public async Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var reader = new StreamReader(request.Source, Encoding.UTF8, detectEncodingFromByteOrderMarks: true,
                leaveOpen: true);
            var text = await reader.ReadToEndAsync(cancellationToken);
            var model = TomlSerializer.Deserialize<TomlTable>(text);
            if (model is null)
            {
                return new FileFormatReadResult { Success = false, Error = "Invalid TOML document." };
            }

            if (!model.TryGetValue("schema", out var schemaObj) ||
                schemaObj is not TomlTable schema ||
                !schema.TryGetValue("version", out var versionObj) ||
                versionObj?.ToString() is not { } version ||
                !SchemaVersion.Equals(version, StringComparison.Ordinal))
            {
                return new FileFormatReadResult
                {
                    Success = false,
                    Error = "TOML_SCHEMA_ERROR: missing or unsupported schema.version."
                };
            }

            if (schema.TryGetValue("hierarchy", out var hierarchy) &&
                (hierarchy is not string strategy || !HierarchyStrategy.Equals(strategy, StringComparison.Ordinal)))
            {
                return new FileFormatReadResult
                {
                    Success = false,
                    Error = $"TOML_SCHEMA_ERROR: unsupported schema.hierarchy. Expected '{HierarchyStrategy}'."
                };
            }

            if (!model.TryGetValue("nodes", out var nodesObj))
            {
                return new FileFormatReadResult { Success = true, Payload = new List<Dictionary<string, object?>>() };
            }

            IEnumerable<TomlTable>? nodes = nodesObj switch
            {
                TomlTableArray tableArray => tableArray,
                TomlArray inlineArray when inlineArray.All(static node => node is TomlTable) =>
                    inlineArray.Cast<TomlTable>(),
                _ => null
            };
            if (nodes is null)
            {
                return new FileFormatReadResult
                {
                    Success = false,
                    Error = "TOML_SCHEMA_ERROR: nodes must be an array of tables."
                };
            }

            var rows = nodes
                .Select(node => new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["nodeId"] = node.TryGetValue("nodeId", out var nodeId) ? nodeId?.ToString() : null,
                    ["parentId"] = node.TryGetValue("parentId", out var parentId) ? parentId?.ToString() : null,
                    ["kind"] = node.TryGetValue("kind", out var kind) ? kind?.ToString() : null,
                    ["name"] = node.TryGetValue("name", out var name) ? name?.ToString() : null,
                    ["sizeBytes"] = node.TryGetValue("sizeBytes", out var sizeBytes) ? sizeBytes?.ToString() : null,
                    ["contentsState"] = node.TryGetValue("contentsState", out var state) ? state?.ToString() : null
                })
                .ToList();

            return new FileFormatReadResult
            {
                Success = true,
                Payload = rows
            };
        }
        catch (Exception exception)
        {
            return new FileFormatReadResult
            {
                Success = false,
                Error = exception.Message
            };
        }
    }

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
                    ["version"] = SchemaVersion,
                    ["hierarchy"] = HierarchyStrategy
                }
            };

            IEnumerable<Dictionary<string, object?>> orderedRows = rows;
            if (!request.PreserveInputOrder)
            {
                orderedRows = rows.OrderBy(
                    row => row.TryGetValue("nodeId", out var id) ? id?.ToString() : null, StringComparer.Ordinal);
            }

            var array = new TomlTableArray();
            foreach (var row in orderedRows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var nodeTable = new TomlTable();

                if (row.TryGetValue("nodeId", out var nodeId) && nodeId is not null)
                    nodeTable["nodeId"] = nodeId.ToString()!;
                if (row.TryGetValue("parentId", out var parentId) && parentId is not null)
                    nodeTable["parentId"] = parentId.ToString()!;
                if (row.TryGetValue("kind", out var kind) && kind is not null) nodeTable["kind"] = kind.ToString()!;
                if (row.TryGetValue("name", out var name) && name is not null) nodeTable["name"] = name.ToString()!;
                if (row.TryGetValue("sizeBytes", out var sizeBytes) && sizeBytes is not null)
                    nodeTable["sizeBytes"] = sizeBytes.ToString()!;
                if (row.TryGetValue("contentsState", out var state) && state is not null)
                    nodeTable["contentsState"] = state.ToString()!;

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

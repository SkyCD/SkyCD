using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CsvHelper;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.FileFormat.Csv.Export.Parsing;

namespace SkyCD.Plugin.FileFormat.Csv.Export;

public sealed class CsvCatalogPlugin : IFileFormatPluginCapability, IDataLossAwareFileFormatCapability
{
    private static readonly string[] HeaderColumns = ["NodeId", "ParentId", "Kind", "Name", "SizeBytes"];
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true,
        throwOnInvalidBytes: true);

    public FileFormatDescriptor SupportedFormat =>
        new(
            FormatId: "skycd-csv",
            DisplayName: "Catalog CSV export",
            Extensions: [".csv"],
            MimeTypes: ["text/csv"],
            CanRead: false,
            CanWrite: true);

    public bool PreservesCatalogScope => false;

    public FileFormatDataLossAssessment AssessDataLoss(FileFormatDataLossRequest request)
    {
        var items = FileFormatDataLossAssessmentBuilder.AssessEntries(request,
            FileFormatEntryFieldSupport.Id | FileFormatEntryFieldSupport.ParentId |
            FileFormatEntryFieldSupport.Kind | FileFormatEntryFieldSupport.Size);
        var affected = request.Entries
            .Where(static entry => !string.IsNullOrWhiteSpace(entry.ContentsState) &&
                !string.Equals(entry.ContentsState.Trim(), "Known", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (affected.Length == 0)
        {
            return new FileFormatDataLossAssessment(items);
        }

        var sample = string.Join(", ", affected.Select(static entry => entry.Name)
            .Where(static name => !string.IsNullOrWhiteSpace(name)).Take(3));
        return new FileFormatDataLossAssessment([
            .. items,
            new(FileFormatDataLossCategories.Entries, FileFormatDataLossFields.ContentsState,
                affected.Length, sample.Length == 0 ? null : sample)
        ]);
    }

    public async Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var reader = new StreamReader(request.Source, StrictUtf8, detectEncodingFromByteOrderMarks: true,
                leaveOpen: true);
            using var csv = CsvReader.Create(reader, new CsvReaderOptions
            {
                Separator = ',',
                HasHeader = false,
                SkipEmptyLines = true,
                MalformedData = CsvMalformedDataHandling.Throw,
                AllowLineBreaksInQuotes = true,
                Mode = CsvMode.Rfc4180
            }, leaveOpen: true);

            var rows = new List<Dictionary<string, object?>>();
            bool hasHeader;
            do
            {
                hasHeader = await csv.ReadAsync(cancellationToken);
            } while (hasHeader && csv.FieldCount == 1 && string.IsNullOrWhiteSpace(csv.GetString(0)));

            if (!hasHeader)
            {
                return new FileFormatReadResult { Success = true, Payload = rows };
            }

            var actualHeader = Enumerable.Range(0, csv.FieldCount).Select(index => csv.GetString(index));
            if (!HeaderColumns.SequenceEqual(actualHeader, StringComparer.OrdinalIgnoreCase))
            {
                return new FileFormatReadResult
                {
                    Success = false,
                    Error = "CSV header must match: NodeId,ParentId,Kind,Name,SizeBytes."
                };
            }

            while (await csv.ReadAsync(cancellationToken))
            {
                if (csv.FieldCount != HeaderColumns.Length)
                {
                    return new FileFormatReadResult
                    {
                        Success = false,
                        Error = $"CSV record {csv.RowNumber} has {csv.FieldCount} fields, expected {HeaderColumns.Length}."
                    };
                }

                rows.Add(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["NodeId"] = csv.GetString(0),
                    ["ParentId"] = csv.GetString(1),
                    ["Kind"] = csv.GetString(2),
                    ["Name"] = csv.GetString(3),
                    ["SizeBytes"] = csv.GetString(4)
                });
            }

            return new FileFormatReadResult
            {
                Success = true,
                Payload = rows
            };
        }
        catch (CsvFormatException exception)
        {
            return new FileFormatReadResult
            {
                Success = false,
                Error = $"CSV record {exception.RecordNumber}: {exception.Message}"
            };
        }
        catch (DecoderFallbackException)
        {
            return new FileFormatReadResult
            {
                Success = false,
                Error = "CSV contains invalid UTF-8. Convert the source file to UTF-8 before importing."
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
            var rows = ResolveRows(request.Payload);
            using var writer = new StreamWriter(request.Target,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);
            await writer.WriteLineAsync(string.Join(",", HeaderColumns).AsMemory(), cancellationToken);

            foreach (var row in rows)
            {
                var values = HeaderColumns
                    .Select(column => EscapeCsv(row.TryGetValue(column, out var value) ? value?.ToString() : null));
                await writer.WriteLineAsync(string.Join(",", values).AsMemory(), cancellationToken);
            }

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

    private static List<Dictionary<string, object?>> ResolveRows(object? payload)
    {
        if (payload is List<Dictionary<string, object?>> rows)
        {
            return rows;
        }

        if (payload is JsonElement { ValueKind: JsonValueKind.Array } arrayElement)
        {
            return arrayElement.EnumerateArray()
                .Select(element => new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["NodeId"] = ReadJsonValue(element, "nodeId"),
                    ["ParentId"] = ReadJsonValue(element, "parentId"),
                    ["Kind"] = ReadJsonValue(element, "kind"),
                    ["Name"] = ReadJsonValue(element, "name"),
                    ["SizeBytes"] = ReadJsonValue(element, "sizeBytes")
                })
                .ToList();
        }

        if (payload is JsonElement { ValueKind: JsonValueKind.Object } objectElement &&
            TryGetJsonProperty(objectElement, "nodes", out var nodesElement) &&
            nodesElement.ValueKind == JsonValueKind.Array)
        {
            return ResolveRows(nodesElement);
        }

        throw new InvalidOperationException("CSV payload must be a row list or JSON array.");
    }

    private static string? ReadJsonValue(JsonElement element, string propertyName)
    {
        if (TryGetJsonProperty(element, propertyName, out var property))
        {
            return property.ToString();
        }

        return null;
    }

    private static bool TryGetJsonProperty(JsonElement element, string propertyName, out JsonElement property)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            property = default;
            return false;
        }

        if (element.TryGetProperty(propertyName, out property))
        {
            return true;
        }

        foreach (var candidate in element.EnumerateObject())
        {
            if (candidate.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
            {
                property = candidate.Value;
                return true;
            }
        }

        property = default;
        return false;
    }

    private static string EscapeCsv(string? value) => CsvParser.Escape(value, ',');
}

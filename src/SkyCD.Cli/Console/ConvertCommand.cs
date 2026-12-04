using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.Cli.Enum;
using SkyCD.Cli.Execution;
using SkyCD.Cli.Extensions;
using SkyCD.Cli.Exceptions;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Cli;
using SkyCD.Plugin.Runtime.Managers;

namespace SkyCD.Cli.Console;

[Command("convert", Description = "Read a catalog file and write a copy in another supported format.",
    Usage = "%AppName% %CmdPath% --in <file> --out <file> [--in-format <id>] [--format <id>] [--json]")]
internal sealed class ConvertCommand : ICliPluginCapability
{
    [DefaultCommand]
    public async Task<int> Execute(
        [Option("in")] string? inputPath = null,
        [Option("out")] string? outputPath = null,
        [Option("in-format")] string? inputFormat = null,
        [Option("format")] string? outputFormat = null,
        [Option("overwrite", Description = "Allow replacing an existing output file.")] bool overwrite = false)
    {
        var context = CliCommandExecutionContextScope.Current
                      ?? throw new CliCommandContextMissingException();
        return (int)await ExecuteConvertAsync(
            System.Console.Out,
            System.Console.Error,
            context.Host.JsonOptions,
            inputPath,
            outputPath,
            inputFormat,
            outputFormat,
            overwrite,
            context.JsonOutput,
            context.FileFormatManager,
            context.CancellationToken);
    }

    private static async Task<CliExitCodes> ExecuteConvertAsync(
        TextWriter stdout,
        TextWriter stderr,
        JsonSerializerOptions jsonOptions,
        string? inputPath,
        string? outputPath,
        string? inputFormat,
        string? outputFormat,
        bool overwrite,
        bool jsonOutput,
        FileFormatManager fileFormatManager,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(inputPath) || string.IsNullOrWhiteSpace(outputPath))
        {
            await stderr.WriteLineAsync("Missing required options: --in <file> --out <file>");
            return CliExitCodes.InvalidArguments;
        }

        var fullInputPath = Path.GetFullPath(inputPath);
        var fullOutputPath = Path.GetFullPath(outputPath);

        if (!File.Exists(fullInputPath))
        {
            await stderr.WriteLineAsync($"Input file not found: {fullInputPath}");
            return CliExitCodes.InvalidArguments;
        }

        if (!overwrite && File.Exists(fullOutputPath))
        {
            await stderr.WriteLineAsync($"Output file already exists: {fullOutputPath}. Use --overwrite to replace it.");
            return CliExitCodes.InvalidArguments;
        }

        var resolvedInputFormat = fileFormatManager.ResolveFormatId(inputFormat, fullInputPath, forWrite: false);
        var resolvedOutputFormat = fileFormatManager.ResolveFormatId(outputFormat, fullOutputPath, forWrite: true);

        await using var source = File.Open(fullInputPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var readResult = await fileFormatManager.ReadAsync(new FileFormatReadRequest
        {
            FormatId = resolvedInputFormat,
            Source = source,
            FileName = Path.GetFileName(fullInputPath),
            SourcePath = fullInputPath
        }, cancellationToken);

        var payload = readResult.Payload
                      ?? throw new CliSourcePayloadMissingException();
        if (payload is IReadOnlyDictionary<string, object?> metadata)
        {
            payload = JsonSerializer.SerializeToElement(metadata);
        }

        var entryLoss = fileFormatManager.AssessDataLoss(
            resolvedOutputFormat, Path.GetFileName(fullOutputPath), BuildLossEntries(payload), []);
        var wrappedPayloadLoss = CsvCatalogPayloadLossInspector.Assess(
            fileFormatManager, resolvedOutputFormat, Path.GetFileName(fullOutputPath), payload);
        var catalogScopeItems = new List<FileFormatDataLossItem>();
        if (string.Equals(resolvedInputFormat, "skycd-json", StringComparison.OrdinalIgnoreCase))
        {
            if (payload is not JsonElement json || !NativeJsonCatalogPayload.HasCatalogRows(json))
            {
                throw new CliInvalidJsonCatalogPayloadException();
            }

            // The SDK read result exposes only the payload, so recover scope from the same input stream.
            source.Position = 0;
            using var reader = new StreamReader(source, leaveOpen: true);
            using var envelope = JsonDocument.Parse(await reader.ReadToEndAsync(cancellationToken));
            if (envelope.RootElement.TryGetProperty("catalogScope", out var scope))
            {
                catalogScopeItems.AddRange(scope.Deserialize<FileFormatDataLossItem[]>(new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                }) ?? []);
            }
        }

        payload = NativeJsonCatalogPayload.NormalizeForOutput(payload, resolvedOutputFormat, catalogScopeItems);
        var scopeLoss = catalogScopeItems.Count == 0
            ? []
            : fileFormatManager.AssessDataLoss(resolvedOutputFormat, Path.GetFileName(fullOutputPath), [],
                catalogScopeItems);
        var additionalWrappedLoss = wrappedPayloadLoss.Where(item => !scopeLoss.Any(scopeItem =>
                scopeItem.Category == item.Category && scopeItem.Name == item.Name &&
                scopeItem.AffectedCount == item.AffectedCount))
            .ToArray();
        var payloadLoss = additionalWrappedLoss.Concat(entryLoss)
            .DistinctBy(static item => (item.Category, item.Name, item.AffectedCount))
            .ToArray();
        var dataLoss = scopeLoss.Concat(payloadLoss)
            .DistinctBy(static item => (item.Category, item.Name, item.AffectedCount));
        await fileFormatManager.WriteFileAsync(resolvedOutputFormat, fullOutputPath, payload, overwrite,
            cancellationToken: cancellationToken, catalogScopeItems: catalogScopeItems);

        foreach (var item in scopeLoss)
        {
            await stderr.WriteLineAsync(
                $"Warning: '{resolvedOutputFormat}' cannot preserve catalog scope '{item.Name}' ({item.AffectedCount}).");
        }

        foreach (var item in jsonOutput ? additionalWrappedLoss : payloadLoss)
        {
            await stderr.WriteLineAsync(
                $"Warning: '{resolvedOutputFormat}' cannot preserve '{item.Name}' ({item.AffectedCount} affected).");
        }

        if (jsonOutput)
        {
            await stdout.WriteJsonAsync(new
            {
                success = true,
                command = "convert",
                inputPath = fullInputPath,
                outputPath = fullOutputPath,
                inputFormatId = resolvedInputFormat,
                outputFormatId = resolvedOutputFormat,
                dataLoss = dataLoss.Select(static item => new
                {
                    category = item.Category,
                    name = item.Name,
                    affectedCount = item.AffectedCount
                })
            }, jsonOptions);
        }
        else
        {
            await stdout.WriteLineAsync(
                $"Converted '{fullInputPath}' ({resolvedInputFormat}) -> '{fullOutputPath}' ({resolvedOutputFormat}).");
        }

        return CliExitCodes.Success;
    }

    private static IReadOnlyList<FileFormatDataLossEntry> BuildLossEntries(object payload)
    {
        var rows = payload switch
        {
            JsonElement json => json,
            IEnumerable<Dictionary<string, object?>> dictionaries => JsonSerializer.SerializeToElement(dictionaries),
            _ => default
        };
        if (rows.ValueKind == JsonValueKind.Object)
        {
            var nodes = ReadField(rows, "nodes");
            rows = nodes.ValueKind == JsonValueKind.Undefined ? ReadField(rows, "items") : nodes;
        }

        if (rows.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var entries = new List<FileFormatDataLossEntry>();
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var properties = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var propertyValues = ReadField(row, "properties");
            if (propertyValues.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in propertyValues.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.Null)
                    {
                        properties[property.Name] = property.Value.ToString();
                    }
                }
            }

            long.TryParse(ReadField(row, "sizeBytes").ToString(), System.Globalization.CultureInfo.InvariantCulture,
                out var size);
            entries.Add(new FileFormatDataLossEntry(
                ReadField(row, "nodeId").ToString(),
                ReadField(row, "parentId").ToString(),
                ReadField(row, "name").ToString(),
                ReadField(row, "kind").ToString(),
                size,
                ReadField(row, "status").ToString(),
                properties));
        }

        return entries;
    }

    private static JsonElement ReadField(JsonElement row, string name)
    {
        if (row.TryGetProperty(name, out var value))
        {
            return value;
        }

        foreach (var property in row.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return default;
    }
}

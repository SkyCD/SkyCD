using System;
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

[Command("convert", Description = "Read a catalog file and write a copy in another supported format.")]
internal sealed class ConvertCommand : ICliPluginCapability
{
    [DefaultCommand]
    public async Task<int> Execute(
        [Option("in")] string? inputPath = null,
        [Option("out")] string? outputPath = null,
        [Option("in-format")] string? inputFormat = null,
        [Option("format")] string? outputFormat = null)
    {
        var context = CliCommandExecutionContextScope.Current
                      ?? throw new CliCommandContextMissingException();
        return (int)await ExecuteConvertAsync(
            context.Host.Stdout,
            context.Host.Stderr,
            context.Host.JsonOptions,
            inputPath,
            outputPath,
            inputFormat,
            outputFormat,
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

        var resolvedInputFormat = fileFormatManager.ResolveFormatId(inputFormat, fullInputPath, forWrite: false);
        var resolvedOutputFormat = fileFormatManager.ResolveFormatId(outputFormat, fullOutputPath, forWrite: true);

        await using var source = File.OpenRead(fullInputPath);
        var readResult = await fileFormatManager.ReadAsync(new FileFormatReadRequest
        {
            FormatId = resolvedInputFormat,
            Source = source,
            FileName = Path.GetFileName(fullInputPath),
            SourcePath = fullInputPath
        }, cancellationToken);

        var payload = readResult.Payload
                      ?? throw new CliSourcePayloadMissingException();
        FileFormatDataLossItem[] catalogScopeItems = [];
        if (string.Equals(resolvedInputFormat, "skycd-json", StringComparison.OrdinalIgnoreCase))
        {
            // The SDK read result exposes only the payload, so recover scope from the same input stream.
            source.Position = 0;
            using var reader = new StreamReader(source, leaveOpen: true);
            using var envelope = JsonDocument.Parse(await reader.ReadToEndAsync(cancellationToken));
            if (envelope.RootElement.TryGetProperty("catalogScope", out var scope))
            {
                catalogScopeItems = scope.Deserialize<FileFormatDataLossItem[]>(new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                }) ?? [];
            }
        }

        var scopeLoss = catalogScopeItems.Length == 0
            ? []
            : fileFormatManager.AssessDataLoss(resolvedOutputFormat, Path.GetFileName(fullOutputPath), [],
                catalogScopeItems);
        var wrappedPayloadLoss = CsvCatalogPayloadLossInspector.Assess(
                fileFormatManager, resolvedOutputFormat, Path.GetFileName(fullOutputPath), payload)
            .Where(item => !scopeLoss.Any(scopeItem =>
                scopeItem.Category == item.Category && scopeItem.Name == item.Name &&
                scopeItem.AffectedCount == item.AffectedCount))
            .ToArray();
        var dataLoss = scopeLoss.Concat(wrappedPayloadLoss)
            .DistinctBy(static item => (item.Category, item.Name, item.AffectedCount))
            .ToArray();
        await fileFormatManager.WriteFileAsync(resolvedOutputFormat, fullOutputPath, payload,
            cancellationToken: cancellationToken, catalogScopeItems: catalogScopeItems);

        foreach (var item in scopeLoss)
        {
            await stderr.WriteLineAsync(
                $"Warning: '{resolvedOutputFormat}' cannot preserve catalog scope '{item.Name}' ({item.AffectedCount}).");
        }

        foreach (var item in wrappedPayloadLoss)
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
}

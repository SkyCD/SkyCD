using System;
using System.IO;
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
        [Option("format")] string? outputFormat = null,
        [Option("overwrite", Description = "Allow replacing an existing output file.")] bool overwrite = false)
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
        await fileFormatManager.WriteFileAsync(resolvedOutputFormat, fullOutputPath, payload, overwrite,
            cancellationToken: cancellationToken, catalogScopeItems: catalogScopeItems);

        foreach (var item in scopeLoss)
        {
            await stderr.WriteLineAsync(
                $"Warning: '{resolvedOutputFormat}' cannot preserve catalog scope '{item.Name}' ({item.AffectedCount}).");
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
                outputFormatId = resolvedOutputFormat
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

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
using SkyCD.Presentation.Catalog;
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

        if (!File.Exists(fullInputPath) && !Directory.Exists(fullInputPath))
        {
            await stderr.WriteLineAsync($"Input file not found: {fullInputPath}");
            return CliExitCodes.InvalidArguments;
        }

        if (!overwrite && File.Exists(fullOutputPath))
        {
            await stderr.WriteLineAsync($"Output file already exists: {fullOutputPath}. Use --overwrite to replace it.");
            return CliExitCodes.InvalidArguments;
        }

        var (resolvedInputFormat, resolvedOutputFormat, dataLoss) = await new CatalogConversion(fileFormatManager)
            .ConvertAsync(fullInputPath, fullOutputPath, inputFormat, outputFormat, overwrite, cancellationToken);

        foreach (var item in dataLoss.DistinctBy(item => (item.Category, item.Name, item.AffectedCount)))
        {
            var detail = item.Category == FileFormatDataLossCategories.Entries
                ? $"'{item.Name}' ({item.AffectedCount} affected)"
                : $"catalog scope '{item.Name}' ({item.AffectedCount})";
            await stderr.WriteLineAsync($"Warning: '{resolvedOutputFormat}' cannot preserve {detail}.");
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
                dataLoss = dataLoss.DistinctBy(static item => (item.Category, item.Name, item.AffectedCount)).Select(static item => new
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

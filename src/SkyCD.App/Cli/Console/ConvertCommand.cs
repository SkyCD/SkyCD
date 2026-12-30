using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.FileFormats;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using CommandDotNet;
using SkyCD.App.DependencyInjection;
using ExitCodes = SkyCD.Extensions.CommandDotNet.Execution.ExitCodes;
using SkyCD.Cli.Execution;
using SkyCD.Extensions.CommandDotNet.Output;
using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.SDK.Console;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Localization;

namespace SkyCD.Cli.Console;

[Command("convert", Description = "core.message.cli_help.convert.description",
    Usage = "%AppName% %CmdPath% --in <file> --out <file> [--in-format <id>] [--format <id>] [--json]")]
internal sealed class ConvertCommand : IConsolePluginCapability, IConsoleCommandJsonOutput
{
    bool IConsoleCommandJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute(
        CliCommandExecutionContext context,
        IConsole console,
        [Option("in")] string? inputPath = null,
        [Option("out")] string? outputPath = null,
        [Option("in-format")] string? inputFormat = null,
        [Option("format")] string? outputFormat = null,
        [Option("overwrite", Description = "core.message.cli_help.convert.overwrite")] bool overwrite = false)
    {
        return await ExecuteConvertAsync(
            console.Out,
            console.Error,
            CliHost.JsonFormat,
            inputPath,
            outputPath,
            inputFormat,
            outputFormat,
            overwrite,
            context.JsonOutput,
            context.FileFormatManager,
            context.CancellationToken);
    }

    private static async Task<int> ExecuteConvertAsync(
        TextWriter stdout,
        TextWriter stderr,
        OutputFormat jsonFormat,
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
            await stderr.WriteLineAsync(CliText.Get("message.cli_convert.missing_options"));
            return ExitCodes.InvalidArguments;
        }

        var fullInputPath = Path.GetFullPath(inputPath);
        var fullOutputPath = Path.GetFullPath(outputPath);

        if (!File.Exists(fullInputPath) && !Directory.Exists(fullInputPath))
        {
            await stderr.WriteLineAsync(CliText.Format("message.cli_convert.input_missing", fullInputPath));
            return ExitCodes.InvalidArguments;
        }

        if (!overwrite && File.Exists(fullOutputPath))
        {
            await stderr.WriteLineAsync(CliText.Format("message.cli_convert.output_exists", fullOutputPath));
            return ExitCodes.InvalidArguments;
        }

        var (resolvedInputFormat, resolvedOutputFormat, dataLoss) = await new CatalogConversion(fileFormatManager)
            .ConvertAsync(fullInputPath, fullOutputPath, inputFormat, outputFormat, overwrite, cancellationToken);

        var localization = ServiceProvider.ResolveHost<ITranslationService>();
        foreach (var line in dataLoss.GetTranslatedItems(localization))
            await stderr.WriteLineAsync(CliText.Format("message.cli_convert.loss_warning", resolvedOutputFormat, line));

        if (jsonOutput)
        {
            await jsonFormat.WriteAsync(stdout, new
            {
                success = true,
                command = "convert",
                inputPath = fullInputPath,
                outputPath = fullOutputPath,
                inputFormatId = resolvedInputFormat,
                outputFormatId = resolvedOutputFormat,
                dataLoss = new
                {
                    categories = dataLoss.CategoryCounts,
                    customReasons = dataLoss.CustomReasonCounts
                }
            });
        }
        else
        {
            await stdout.WriteLineAsync(
                CliText.Format("message.cli_convert.converted", fullInputPath, resolvedInputFormat, fullOutputPath, resolvedOutputFormat));
        }

        return ExitCodes.Success;
    }
}

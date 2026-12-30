using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using CommandDotNet;
using ExitCodes = SkyCD.Extensions.CommandDotNet.Execution.ExitCodes;
using SkyCD.Cli.Execution;
using SkyCD.Extensions.CommandDotNet.Output;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Console;

namespace SkyCD.Cli.Console.FileFormats;

[Command("list", Description = "core.message.cli_help.file_formats_list.description",
    Usage = "%AppName% %CmdPath% [--json]")]
internal sealed class FileFormatsListCommand : IConsolePluginCapability, IConsoleCommandJsonOutput
{
    bool IConsoleCommandJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute(CliCommandExecutionContext context, IConsole console)
    {
        return await ExecuteListFormatsAsync(
            console.Out,
            context.JsonOutput,
            CliHost.JsonFormat,
            context.FileFormatManager,
            context.PluginDirectory);
    }

    private static async Task<int> ExecuteListFormatsAsync(
        TextWriter stdout,
        bool jsonOutput,
        OutputFormat jsonFormat,
        FileFormatManager fileFormatManager,
        string? pluginDirectory)
    {
        var formats = fileFormatManager.GetOpenFormats()
            .Concat(fileFormatManager.GetSaveFormats())
            .GroupBy(static format => format.FormatId, StringComparer.OrdinalIgnoreCase)
            .Select(static group => group.First())
            .OrderBy(static format => format.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (jsonOutput)
        {
            await jsonFormat.WriteAsync(stdout, formats);
            return ExitCodes.Success;
        }

        if (formats.Count == 0)
        {
            await stdout.WriteLineAsync(CliText.Get("message.cli_file_formats.empty"));
            await stdout.WriteLineAsync(CliText.Format("message.cli_file_formats.directory", pluginDirectory ?? CliText.Get("message.cli.directory_not_configured")));
            return ExitCodes.Success;
        }

        foreach (var format in formats)
        {
            await stdout.WriteLineAsync(
                $"{format.FormatId,-16} {format.DisplayName} [{string.Join(", ", format.Extensions)}]");
        }

        return ExitCodes.Success;
    }
}

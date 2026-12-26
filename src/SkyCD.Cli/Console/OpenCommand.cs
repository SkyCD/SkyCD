using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using CommandDotNet;
using SkyCD.Cli.Enum;
using SkyCD.Cli.Execution;
using SkyCD.Cli.Extensions;
using SkyCD.Cli.Exceptions;
using SkyCD.SDK.Console;
using SkyCD.Plugin.Runtime.Managers;

namespace SkyCD.Cli.Console;

[Command("open", Description = "core.message.cli_help.open.description",
    Usage = "%AppName% %CmdPath% <file> [--format <id>] [--json]")]
internal sealed class OpenCommand : IConsolePluginCapability, IConsoleCommandJsonOutput
{
    bool IConsoleCommandJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute(
        [Operand] string? file = null,
        [Option("format")] string? formatId = null)
    {
        var context = CliCommandExecutionContextScope.Current
                      ?? throw new CliCommandContextMissingException();
        return (int)await ExecuteOpenAsync(
            System.Console.Out,
            System.Console.Error,
            context.Host.JsonOptions,
            file,
            formatId,
            context.JsonOutput,
            context.FileFormatManager,
            context.CancellationToken);
    }

    private static async Task<CliExitCodes> ExecuteOpenAsync(
        TextWriter stdout,
        TextWriter stderr,
        JsonSerializerOptions jsonOptions,
        string? file,
        string? formatId,
        bool jsonOutput,
        FileFormatManager fileFormatManager,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(file))
        {
            await stderr.WriteLineAsync(CliText.Get("message.cli_open.missing_file"));
            return CliExitCodes.InvalidArguments;
        }

        var fullPath = Path.GetFullPath(file);
        if (!File.Exists(fullPath))
        {
            await stderr.WriteLineAsync(CliText.Format("message.cli_open.file_missing", fullPath));
            return CliExitCodes.InvalidArguments;
        }

        var resolvedFormat = fileFormatManager.ResolveFormatId(formatId, fullPath, forWrite: false);
        using var catalog = await fileFormatManager.ReadCatalog(fullPath, resolvedFormat, cancellationToken).ConfigureAwait(false);
        await foreach (var _ in catalog.Items.GetAll(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (jsonOutput)
        {
            await stdout.WriteJsonAsync(new
            {
                success = true,
                command = "open",
                file = fullPath,
                formatId = resolvedFormat
            }, jsonOptions);
        }
        else
        {
            await stdout.WriteLineAsync(CliText.Format("message.cli_open.opened", fullPath, resolvedFormat));
        }

        return CliExitCodes.Success;
    }
}

using CommandDotNet;
using SkyCD.SDK.Console;

namespace SkyCD.Cli.Console.FileFormats;

[Command("fileformats", Description = "core.message.cli_help.file_formats.description")]
internal sealed class FileFormatsCommand : IConsolePluginCapability
{
    [Subcommand] public FileFormatsListCommand List { get; } = new();
}
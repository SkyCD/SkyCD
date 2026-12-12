using CommandDotNet;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Cli.Console.FileFormats;

[Command("fileformats", Description = "core.message.cli_help.file_formats.description")]
internal sealed class FileFormatsCommand : ICliPluginCapability
{
    [Subcommand] public FileFormatsListCommand List { get; } = new();
}
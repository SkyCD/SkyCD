using CommandDotNet;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Cli.Console.FileFormats;

[Command("fileformats", Description = "Browse the commands for discovering catalog file formats.")]
internal sealed class FileFormatsCommand : ICliPluginCapability
{
    [Subcommand] public FileFormatsListCommand List { get; } = new();
}
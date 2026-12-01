using CommandDotNet;
using SkyCD.Cli.Console.FileFormats;
using SkyCD.Cli.Console.Plugins;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Cli.Console;

[Command("skycd", ExtendedHelpText = "Use --json with open, convert, plugins list, or fileformats list for JSON output.")]
internal sealed class RootCommand : ICliPluginCapability
{
    [Subcommand] public OpenCommand Open { get; } = new();

    [Subcommand] public ConvertCommand Convert { get; } = new();

    [Subcommand] public FileFormatsCommand FileFormats { get; } = new();

    [Subcommand] public PluginsCommand Plugins { get; } = new();
}

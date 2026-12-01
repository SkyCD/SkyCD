using CommandDotNet;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Cli.Console.Plugins;

[Command("plugins", Description = "Browse the commands for inspecting installed SkyCD plugins.")]
internal sealed class PluginsCommand : ICliPluginCapability
{
    [Subcommand] public PluginsListSubcommand List { get; } = new();
}
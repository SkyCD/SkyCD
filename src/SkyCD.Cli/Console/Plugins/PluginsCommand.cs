using CommandDotNet;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Cli.Console.Plugins;

[Command("plugins", Description = "Browse the Marketplace and manage SkyCD plugins.")]
internal sealed class PluginsCommand : ICliPluginCapability
{
    [Subcommand] public PluginsListSubcommand List { get; } = new();
    [Subcommand] public PluginsSearchSubcommand Search { get; } = new();
    [Subcommand] public PluginsInstallSubcommand Install { get; } = new();
    [Subcommand] public PluginsUninstallSubcommand Uninstall { get; } = new();
    [Subcommand] public PluginsUpdateSubcommand Update { get; } = new();
    [Subcommand] public PluginsUpgradeSubcommand Upgrade { get; } = new();
    [Subcommand] public PluginsEnableSubcommand Enable { get; } = new();
    [Subcommand] public PluginsDisableSubcommand Disable { get; } = new();
}

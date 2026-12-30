using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.SDK.Console;

namespace SkyCD.Cli.Console.Plugins;

[Command("upgrade", Description = "core.message.cli_help.plugins_upgrade.description")]
internal sealed class PluginsUpgradeSubcommand : IConsoleCommandJsonOutput
{
    bool IConsoleCommandJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute(CliPluginManagement management, [Operand] string? pluginId = null) =>
        (int)await management.UpgradeAsync(pluginId);
}

using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.SDK.Console;

namespace SkyCD.Cli.Console.Plugins;

[Command("upgrade", Description = "core.message.cli_help.plugins_upgrade.description")]
internal sealed class PluginsUpgradeSubcommand : IConsoleCommandJsonOutput
{
    bool IConsoleCommandJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute([Operand] string? pluginId = null) =>
        (int)await CliPluginManagement.Current.UpgradeAsync(pluginId);
}

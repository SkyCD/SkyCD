using System.Threading.Tasks;
using CommandDotNet;

namespace SkyCD.Cli.Console.Plugins;

[Command("enable", Description = "core.message.cli_help.plugins_enable.description")]
internal sealed class PluginsEnableSubcommand
{
    [DefaultCommand]
    public async Task<int> Execute([Operand] string pluginId) =>
        (int)await CliPluginManagement.Current.SetEnabledAsync(pluginId, true);
}

using System.Threading.Tasks;
using CommandDotNet;

namespace SkyCD.Cli.Console.Plugins;

[Command("uninstall", Description = "core.message.cli_help.plugins_uninstall.description")]
internal sealed class PluginsUninstallSubcommand
{
    [DefaultCommand]
    public async Task<int> Execute([Operand] string pluginId) =>
        (int)await CliPluginManagement.Current.UninstallAsync(pluginId);
}

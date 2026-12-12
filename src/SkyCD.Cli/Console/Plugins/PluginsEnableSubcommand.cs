using System.Threading.Tasks;
using CommandDotNet;

namespace SkyCD.Cli.Console.Plugins;

[Command("enable", Description = "Enable an installed plugin by plugin ID on the next launch.")]
internal sealed class PluginsEnableSubcommand
{
    [DefaultCommand]
    public async Task<int> Execute([Operand] string pluginId) =>
        (int)await CliPluginManagement.Current.SetEnabledAsync(pluginId, true);
}

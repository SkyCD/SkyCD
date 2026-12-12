using System.Threading.Tasks;
using CommandDotNet;

namespace SkyCD.Cli.Console.Plugins;

[Command("disable", Description = "Disable an installed plugin by plugin ID on the next launch.")]
internal sealed class PluginsDisableSubcommand
{
    [DefaultCommand]
    public async Task<int> Execute([Operand] string pluginId) =>
        (int)await CliPluginManagement.Current.SetEnabledAsync(pluginId, false);
}

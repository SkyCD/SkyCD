using System.Threading.Tasks;
using CommandDotNet;

namespace SkyCD.Cli.Console.Plugins;

[Command("uninstall", Description = "Remove a Marketplace installation by plugin or package ID.")]
internal sealed class PluginsUninstallSubcommand
{
    [DefaultCommand]
    public async Task<int> Execute([Operand] string pluginId) =>
        (int)await CliPluginManagement.Current.UninstallAsync(pluginId);
}

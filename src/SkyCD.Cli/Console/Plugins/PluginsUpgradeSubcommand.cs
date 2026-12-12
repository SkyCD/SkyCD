using System.Threading.Tasks;
using CommandDotNet;

namespace SkyCD.Cli.Console.Plugins;

[Command("upgrade", Description = "Upgrade one Marketplace installation, or upgrade all when no ID is supplied.")]
internal sealed class PluginsUpgradeSubcommand
{
    [DefaultCommand]
    public async Task<int> Execute([Operand] string? pluginId = null) =>
        (int)await CliPluginManagement.Current.UpgradeAsync(pluginId);
}

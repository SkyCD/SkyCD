using System.Threading.Tasks;
using CommandDotNet;

namespace SkyCD.Cli.Console.Plugins;

[Command("update", Description = "Update one Marketplace installation, or update all when no ID is supplied.")]
internal sealed class PluginsUpdateSubcommand
{
    [DefaultCommand]
    public async Task<int> Execute([Operand] string? pluginId = null) =>
        (int)await CliPluginManagement.Current.UpdateAsync(pluginId);
}

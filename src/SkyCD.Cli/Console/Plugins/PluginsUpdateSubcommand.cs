using System.Threading.Tasks;
using CommandDotNet;

namespace SkyCD.Cli.Console.Plugins;

[Command("update", Description = "core.message.cli_help.plugins_update.description")]
internal sealed class PluginsUpdateSubcommand
{
    [DefaultCommand]
    public async Task<int> Execute() => (int)await CliPluginManagement.Current.UpdateAsync();
}

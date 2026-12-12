using System.Threading.Tasks;
using CommandDotNet;

namespace SkyCD.Cli.Console.Plugins;

[Command("search", Description = "core.message.cli_help.plugins_search.description")]
internal sealed class PluginsSearchSubcommand
{
    [DefaultCommand]
    public async Task<int> Execute([Operand] string? query = null) =>
        (int)await CliPluginManagement.Current.SearchAsync(query);
}

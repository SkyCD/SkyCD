using System.Threading.Tasks;
using CommandDotNet;

namespace SkyCD.Cli.Console.Plugins;

[Command("search", Description = "Search Marketplace packages, optionally filtering by ID or title.")]
internal sealed class PluginsSearchSubcommand
{
    [DefaultCommand]
    public async Task<int> Execute([Operand] string? query = null) =>
        (int)await CliPluginManagement.Current.SearchAsync(query);
}

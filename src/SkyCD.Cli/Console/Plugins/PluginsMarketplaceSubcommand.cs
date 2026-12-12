using System.Threading.Tasks;
using CommandDotNet;

namespace SkyCD.Cli.Console.Plugins;

[Command("marketplace", Description = "List Marketplace packages, optionally filtering by ID or title.")]
internal sealed class PluginsMarketplaceSubcommand
{
    [DefaultCommand]
    public async Task<int> Execute([Operand] string? query = null) =>
        (int)await CliPluginManagement.Current.ListMarketplaceAsync(query);
}

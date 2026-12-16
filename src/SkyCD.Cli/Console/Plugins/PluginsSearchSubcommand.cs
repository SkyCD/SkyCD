using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Cli.Console.Plugins;

[Command("search", Description = "core.message.cli_help.plugins_search.description")]
internal sealed class PluginsSearchSubcommand : ISupportsJsonOutput
{
    bool ISupportsJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute([Operand] string? query = null) =>
        (int)await CliPluginManagement.Current.SearchAsync(query);
}

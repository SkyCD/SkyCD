using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.SDK.Console;

namespace SkyCD.Cli.Console.Plugins;

[Command("search", Description = "core.message.cli_help.plugins_search.description")]
internal sealed class PluginsSearchSubcommand : IConsoleCommandJsonOutput
{
    bool IConsoleCommandJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute(CliPluginManagement management, [Operand] string? query = null) =>
        (int)await management.SearchAsync(query);
}

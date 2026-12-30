using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.SDK.Console;

namespace SkyCD.Cli.Console.Plugins;

[Command("update", Description = "core.message.cli_help.plugins_update.description")]
internal sealed class PluginsUpdateSubcommand : IConsoleCommandJsonOutput
{
    bool IConsoleCommandJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute(CliPluginManagement management) => (int)await management.UpdateAsync();
}

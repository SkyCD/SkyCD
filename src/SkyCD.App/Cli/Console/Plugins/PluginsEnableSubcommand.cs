using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.SDK.Console;

namespace SkyCD.Cli.Console.Plugins;

[Command("enable", Description = "core.message.cli_help.plugins_enable.description")]
internal sealed class PluginsEnableSubcommand : IConsoleCommandJsonOutput
{
    bool IConsoleCommandJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute(CliPluginManagement management, [Operand] string pluginId) =>
        (int)await management.SetEnabledAsync(pluginId, true);
}

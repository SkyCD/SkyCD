using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.SDK.Console;

namespace SkyCD.Cli.Console.Plugins;

[Command("disable", Description = "core.message.cli_help.plugins_disable.description")]
internal sealed class PluginsDisableSubcommand : IConsoleCommandJsonOutput
{
    bool IConsoleCommandJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute(CliPluginManagement management, [Operand] string pluginId) =>
        (int)await management.SetEnabledAsync(pluginId, false);
}

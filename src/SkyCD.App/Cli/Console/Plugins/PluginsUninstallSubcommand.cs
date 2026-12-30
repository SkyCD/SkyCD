using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.SDK.Console;

namespace SkyCD.Cli.Console.Plugins;

[Command("uninstall", Description = "core.message.cli_help.plugins_uninstall.description")]
internal sealed class PluginsUninstallSubcommand : IConsoleCommandJsonOutput
{
    bool IConsoleCommandJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute(CliPluginManagement management, [Operand] string pluginId) =>
        (int)await management.UninstallAsync(pluginId);
}

using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.SDK.Console;

namespace SkyCD.Cli.Console.Plugins;

[Command("install", Description = "core.message.cli_help.plugins_install.description")]
internal sealed class PluginsInstallSubcommand : IConsoleCommandJsonOutput
{
    bool IConsoleCommandJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute([Operand] string packageId) =>
        (int)await CliPluginManagement.Current.InstallAsync(packageId);
}

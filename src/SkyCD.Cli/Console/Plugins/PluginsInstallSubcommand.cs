using System.Threading.Tasks;
using CommandDotNet;

namespace SkyCD.Cli.Console.Plugins;

[Command("install", Description = "core.message.cli_help.plugins_install.description")]
internal sealed class PluginsInstallSubcommand
{
    [DefaultCommand]
    public async Task<int> Execute([Operand] string packageId) =>
        (int)await CliPluginManagement.Current.InstallAsync(packageId);
}

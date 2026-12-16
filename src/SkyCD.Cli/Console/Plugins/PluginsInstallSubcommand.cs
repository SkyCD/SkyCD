using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Cli.Console.Plugins;

[Command("install", Description = "core.message.cli_help.plugins_install.description")]
internal sealed class PluginsInstallSubcommand : ISupportsJsonOutput
{
    bool ISupportsJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute([Operand] string packageId) =>
        (int)await CliPluginManagement.Current.InstallAsync(packageId);
}

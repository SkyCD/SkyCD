using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Cli.Console.Plugins;

[Command("upgrade", Description = "core.message.cli_help.plugins_upgrade.description")]
internal sealed class PluginsUpgradeSubcommand : ISupportsJsonOutput
{
    bool ISupportsJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute([Operand] string? pluginId = null) =>
        (int)await CliPluginManagement.Current.UpgradeAsync(pluginId);
}

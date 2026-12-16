using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Cli.Console.Plugins;

[Command("disable", Description = "core.message.cli_help.plugins_disable.description")]
internal sealed class PluginsDisableSubcommand : ISupportsJsonOutput
{
    bool ISupportsJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute([Operand] string pluginId) =>
        (int)await CliPluginManagement.Current.SetEnabledAsync(pluginId, false);
}

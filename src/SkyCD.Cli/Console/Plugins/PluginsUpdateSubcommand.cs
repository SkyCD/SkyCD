using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Cli.Console.Plugins;

[Command("update", Description = "core.message.cli_help.plugins_update.description")]
internal sealed class PluginsUpdateSubcommand : ISupportsJsonOutput
{
    bool ISupportsJsonOutput.JsonOutput { get; set; }

    [DefaultCommand]
    public async Task<int> Execute() => (int)await CliPluginManagement.Current.UpdateAsync();
}

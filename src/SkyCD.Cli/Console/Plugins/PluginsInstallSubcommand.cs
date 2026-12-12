using System.Threading.Tasks;
using CommandDotNet;

namespace SkyCD.Cli.Console.Plugins;

[Command("install", Description = "Install a compatible Marketplace package by package ID.")]
internal sealed class PluginsInstallSubcommand
{
    [DefaultCommand]
    public async Task<int> Execute([Operand] string packageId) =>
        (int)await CliPluginManagement.Current.InstallAsync(packageId);
}

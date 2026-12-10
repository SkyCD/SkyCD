using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.Cli.Enum;
using SkyCD.Cli.Execution;
using SkyCD.Cli.Extensions;
using SkyCD.Cli.Exceptions;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Cli.Console.Plugins;

[Command("list", Description = "List installed plugins, their capabilities, supported formats, and available CLI commands.",
    Usage = "%AppName% %CmdPath% [--json]")]
internal sealed class PluginsListSubcommand : ICliPluginCapability
{
    [DefaultCommand]
    public async Task<int> Execute()
    {
        var context = CliCommandExecutionContextScope.Current
                      ?? throw new CliCommandContextMissingException();
        return (int)await ExecutePluginsListAsync(
            System.Console.Out,
            context.JsonOutput,
            context.Host.JsonOptions,
            context.Registry,
            context.FileFormatManager,
            context.PluginInventory,
            context.PluginDirectory);
    }

    internal static async Task<CliExitCodes> ExecutePluginsListAsync(
        TextWriter stdout,
        bool jsonOutput,
        JsonSerializerOptions jsonOptions,
        CliContributionRegistry registry,
        FileFormatManager fileFormatManager,
        IReadOnlyList<CliPluginInventoryEntry> pluginInventory,
        string? pluginDirectory)
    {
        var availableFormatIds = fileFormatManager.GetOpenFormats()
            .Concat(fileFormatManager.GetSaveFormats())
            .Select(static format => format.FormatId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var pluginInfo = pluginInventory
            .Select(entry => new
            {
                PluginId = entry.Plugin.Id,
                DisplayName = entry.Plugin.Name,
                Status = entry.IsActive ? "active" : entry.IsEnabled ? "inactive" : "disabled",
                Capabilities = entry.Plugin.Capabilities.Select(static capability => capability.GetType().Name)
                    .OrderBy(static name => name).ToArray(),
                Formats = entry.IsActive
                    ? entry.Plugin.Capabilities.Select(static capability => capability switch
                        {
                            IFileReader reader => reader.SupportedFormat.FormatId,
                            IFileWriter writer => writer.SupportedFormat.FormatId,
                            _ => null
                        }).OfType<string>()
                        .Where(availableFormatIds.Contains)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(static id => id)
                        .ToArray()
                    : Array.Empty<string>()
            })
            .OrderBy(static plugin => plugin.PluginId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (jsonOutput)
        {
            await stdout.WriteJsonAsync(new
            {
                plugins = pluginInfo,
                cliCommands = registry.CommandPaths.OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                cliCommandDescriptions = registry.CommandDescriptions,
                pluginDirectory
            }, jsonOptions);
            return CliExitCodes.Success;
        }

        if (pluginInfo.Count == 0)
        {
            await stdout.WriteLineAsync("No installed plugins found.");
        }
        else
        {
            foreach (var plugin in pluginInfo)
            {
                var formats = plugin.Formats.Length == 0 ? "-" : string.Join(", ", plugin.Formats);
                await stdout.WriteLineAsync($"{plugin.PluginId} ({plugin.DisplayName}) [{plugin.Status}]");
                await stdout.WriteLineAsync($"  capabilities: {string.Join(", ", plugin.Capabilities)}");
                await stdout.WriteLineAsync($"  formats: {formats}");
            }
        }

        var pluginCommands = registry.CommandPaths.OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (pluginCommands.Length > 0)
        {
            await stdout.WriteLineAsync("Plugin CLI commands:");
            foreach (var path in pluginCommands)
            {
                await stdout.WriteLineAsync($"  {path}");
            }
        }

        await stdout.WriteLineAsync($"Plugin directories checked: {pluginDirectory ?? "(not configured)"}");

        return CliExitCodes.Success;
    }
}

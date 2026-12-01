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
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Cli.Console.Plugins;

[Command("list", Description = "List installed plugins, their capabilities, supported formats, and available CLI commands.")]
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
            context.DiscoveredPlugins,
            context.PluginDirectory);
    }

    private static async Task<CliExitCodes> ExecutePluginsListAsync(
        TextWriter stdout,
        bool jsonOutput,
        JsonSerializerOptions jsonOptions,
        CliContributionRegistry registry,
        FileFormatManager fileFormatManager,
        IReadOnlyList<DiscoveredPlugin> discoveredPlugins,
        string? pluginDirectory)
    {
        var availableFormatIds = fileFormatManager.GetOpenFormats()
            .Concat(fileFormatManager.GetSaveFormats())
            .Select(static format => format.FormatId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var formatsByPlugin = discoveredPlugins
            .ToDictionary(
                static plugin => plugin.Id,
                plugin => plugin.Capabilities
                    .OfType<IFileFormatPluginCapability>()
                    .Select(static capability => capability.SupportedFormat.FormatId)
                    .Where(formatId => availableFormatIds.Contains(formatId))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(static id => id)
                    .ToArray(),
                StringComparer.OrdinalIgnoreCase)
            .Where(static item => item.Value.Length > 0)
            .ToDictionary(
                static item => item.Key,
                static item => item.Value,
                StringComparer.OrdinalIgnoreCase);

        var pluginInfo = discoveredPlugins
            .Select(plugin => new
            {
                PluginId = plugin.Id,
                DisplayName = plugin.Name,
                Capabilities = plugin.Capabilities.Select(static capability => capability.GetType().Name)
                    .OrderBy(static name => name).ToArray(),
                Formats = formatsByPlugin.TryGetValue(plugin.Id, out var formats)
                    ? formats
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
            await stdout.WriteLineAsync("No plugins loaded.");
        }
        else
        {
            foreach (var plugin in pluginInfo)
            {
                var formats = plugin.Formats.Length == 0 ? "-" : string.Join(", ", plugin.Formats);
                await stdout.WriteLineAsync($"{plugin.PluginId} ({plugin.DisplayName})");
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

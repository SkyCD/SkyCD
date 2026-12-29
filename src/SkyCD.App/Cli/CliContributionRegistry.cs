using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using CommandDotNet;
using SkyCD.Extensions.CommandDotNet;
using SkyCD.SDK.Console;

namespace SkyCD.Cli;

internal sealed class CliContributionRegistry : IDisposable
{
    private readonly DynamicCommandRegistry<IConsolePluginCapability> registry = new();

    public IReadOnlyList<string> Errors { get; private set; } = [];

    public IReadOnlyCollection<string> CommandPaths => registry.CommandPaths;

    internal IEnumerable<RegisteredCommand<IConsolePluginCapability>> RegisteredCommands =>
        registry.Commands.Where(command => registry.GetCollisions(command.CommandPath).Count == 0);

    public IReadOnlyDictionary<string, string?> CommandDescriptions => registry.Commands.ToDictionary(
        static command => command.CommandPath,
        static command => CliText.ResolveHelp(command.CommandInstance.GetType().GetCustomAttribute<CommandAttribute>()?.Description,
            CultureInfo.GetCultureInfo("en")),
        StringComparer.OrdinalIgnoreCase);

    public void Register(IEnumerable<IConsolePluginCapability> capabilities)
    {
        registry.Register(capabilities, GetOwnerId);
        Errors = registry.InvalidCommands.Select(static capability =>
                CliText.Format("message.cli.missing_command_attribute", GetOwnerId(capability),
                    capability.GetType().FullName ?? capability.GetType().Name))
            .Concat(registry.Collisions.Select(FormatCollision))
            .ToArray();
    }

    public RegisteredCommand<IConsolePluginCapability>? ResolveCommand(IReadOnlyList<string> args, out int consumedTokens) =>
        registry.ResolveCommand(args, out consumedTokens);

    public IReadOnlyList<string> GetCollisionErrors(string commandPath) =>
        registry.GetCollisions(commandPath).Select(FormatCollision).ToArray();

    public void Dispose()
    {
        // Kept for compatibility with existing call sites and lifecycle patterns.
    }

    private static string GetOwnerId(IConsolePluginCapability capability) =>
        capability.GetType().Assembly.GetName().Name ?? capability.GetType().FullName ?? "unknown";

    private static string FormatCollision(CommandCollision collision) =>
        CliText.Format("message.cli.command_collision", collision.CommandPath, collision.ExistingOwnerId,
            collision.ConflictingOwnerId);
}

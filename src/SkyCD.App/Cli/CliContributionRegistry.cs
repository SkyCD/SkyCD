using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using CommandDotNet;
using SkyCD.SDK.Console;

namespace SkyCD.Cli;

internal sealed class CliContributionRegistry : IDisposable
{
    private static readonly StringComparer CommandComparer = StringComparer.OrdinalIgnoreCase;
    private readonly HashSet<string> commandPaths = new(CommandComparer);
    private readonly Dictionary<string, string> commandOwners = new(CommandComparer);
    private readonly Dictionary<string, RegisteredCliContribution> commandHandlers = new(CommandComparer);
    private readonly Dictionary<string, List<string>> collisionErrors = new(CommandComparer);

    public IReadOnlyList<string> Errors { get; private set; } = [];

    public IReadOnlyCollection<string> CommandPaths => commandPaths.ToArray();

    internal IEnumerable<RegisteredCliContribution> RegisteredCommands => commandHandlers.Values
        .Where(command => !collisionErrors.ContainsKey(command.CommandPath));

    public IReadOnlyDictionary<string, string?> CommandDescriptions => commandHandlers.ToDictionary(
        static pair => pair.Key,
        static pair => CliText.ResolveHelp(pair.Value.CommandInstance.GetType().GetCustomAttribute<CommandAttribute>()?.Description,
            CultureInfo.GetCultureInfo("en")),
        CommandComparer);

    public void Register(IEnumerable<IConsolePluginCapability> capabilities)
    {
        commandPaths.Clear();
        commandOwners.Clear();
        commandHandlers.Clear();
        collisionErrors.Clear();

        var capabilitySet = capabilities
            .Where(static capability => capability is not null)
            .ToArray();
        var parentMap = BuildParentMap(capabilitySet);

        var errors = new List<string>();
        foreach (var capability in capabilitySet)
        {
            var ownerId = capability.GetType().Assembly.GetName().Name ?? capability.GetType().FullName ?? "unknown";
            RegisterContribution(ownerId, capability, parentMap, errors);
        }

        Errors = errors;
    }

    public RegisteredCliContribution? ResolveCommand(IReadOnlyList<string> args, out int consumedTokens)
    {
        consumedTokens = 0;

        for (var index = args.Count; index >= 1; index--)
        {
            var path = NormalizePath(args.Take(index));
            if (!commandHandlers.TryGetValue(path, out var contribution))
            {
                continue;
            }

            consumedTokens = index;
            return contribution;
        }

        return null;
    }

    public IReadOnlyList<string> GetCollisionErrors(string commandPath) =>
        collisionErrors.TryGetValue(commandPath, out var messages) ? messages : [];

    public void Dispose()
    {
        // Kept for compatibility with existing call sites and lifecycle patterns.
    }

    private void RegisterContribution(
        string ownerId,
        IConsolePluginCapability capability,
        IReadOnlyDictionary<IConsolePluginCapability, IConsolePluginCapability> parentMap,
        ICollection<string> errors)
    {
        var commandPath = BuildCommandPath(capability, parentMap);
        if (string.IsNullOrWhiteSpace(commandPath))
        {
            errors.Add(
                CliText.Format("message.cli.missing_command_attribute", ownerId, capability.GetType().FullName ?? capability.GetType().Name));
            return;
        }

        var normalizedPath = NormalizePath(commandPath);
        if (!commandPaths.Add(normalizedPath))
        {
            var existingOwner = commandOwners.TryGetValue(normalizedPath, out var owner) ? owner : "unknown";
            var message = CliText.Format("message.cli.command_collision", normalizedPath, existingOwner, ownerId);
            errors.Add(message);
            if (!collisionErrors.TryGetValue(normalizedPath, out var messages))
            {
                collisionErrors.Add(normalizedPath, messages = []);
            }

            messages.Add(message);
            return;
        }

        commandOwners[normalizedPath] = ownerId;
        commandHandlers[normalizedPath] = new RegisteredCliContribution(ownerId, normalizedPath, capability);
    }

    private static IReadOnlyDictionary<IConsolePluginCapability, IConsolePluginCapability> BuildParentMap(
        IReadOnlyCollection<IConsolePluginCapability> capabilities)
    {
        var parentByChild = new Dictionary<IConsolePluginCapability, IConsolePluginCapability>(ReferenceEqualityComparer.Instance);
        var capabilitySet = capabilities.ToHashSet(ReferenceEqualityComparer.Instance);

        foreach (var parent in capabilities)
        {
            foreach (var property in parent.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public |
                                                                    BindingFlags.NonPublic))
            {
                if (property.GetCustomAttribute<SubcommandAttribute>() is null)
                {
                    continue;
                }

                if (property.GetValue(parent) is not IConsolePluginCapability child)
                {
                    continue;
                }

                if (!capabilitySet.Contains(child))
                {
                    continue;
                }

                parentByChild.TryAdd(child, parent);
            }
        }

        return parentByChild;
    }

    private static string BuildCommandPath(
        IConsolePluginCapability capability,
        IReadOnlyDictionary<IConsolePluginCapability, IConsolePluginCapability> parentMap)
    {
        var segments = new Stack<string>();
        var cursor = capability;
        while (true)
        {
            var segment = GetDeclaredCommandName(cursor.GetType());
            if (!string.IsNullOrWhiteSpace(segment))
            {
                segments.Push(segment.Trim());
            }

            if (!parentMap.TryGetValue(cursor, out var parent))
            {
                break;
            }

            cursor = parent;
        }

        return string.Join(' ', segments);
    }

    private static string GetDeclaredCommandName(Type commandType)
    {
        var commandAttributeData =
            commandType.CustomAttributes.FirstOrDefault(attribute =>
                attribute.AttributeType.Name == "CommandAttribute");
        if (commandAttributeData is null)
        {
            return string.Empty;
        }

        if (commandAttributeData.ConstructorArguments.Count > 0
            && commandAttributeData.ConstructorArguments[0].ArgumentType == typeof(string)
            && commandAttributeData.ConstructorArguments[0].Value is string ctorValue
            && !string.IsNullOrWhiteSpace(ctorValue))
        {
            return ctorValue.Trim();
        }

        return string.Empty;
    }

    private static string NormalizePath(IEnumerable<string> tokens)
    {
        return string.Join(' ', tokens)
            .Trim()
            .ToLowerInvariant();
    }

    private static string NormalizePath(string path)
    {
        return NormalizePath(path.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }
}

internal sealed record RegisteredCliContribution(
    string OwnerId,
    string CommandPath,
    IConsolePluginCapability CommandInstance);

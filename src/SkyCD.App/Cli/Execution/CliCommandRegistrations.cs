using System;
using System.Collections.Generic;
using System.Reflection;
using CommandDotNet;
using DryIoc;
using SkyCD.SDK.Console;

namespace SkyCD.Cli.Execution;

internal static class CliCommandRegistrations
{
    internal static void Register(IRegistrator container, AppRunner runner, object rootCommand)
    {
        foreach (var (type, _) in runner.GetCommandClassTypes())
        {
            container.RegisterDelegate(type, _ => ResolveCommand(type, rootCommand),
                setup: Setup.With(preventDisposal: true),
                ifAlreadyRegistered: IfAlreadyRegistered.Keep);
        }
    }

    private static object ResolveCommand(Type type, object rootCommand)
    {
        var instance = FindCommand(type, rootCommand, new HashSet<object>(ReferenceEqualityComparer.Instance))
                       ?? Activator.CreateInstance(type)!;
        if (rootCommand is IConsoleCommandJsonOutput root && instance is IConsoleCommandJsonOutput command)
        {
            command.JsonOutput = root.JsonOutput;
        }

        return instance;
    }

    private static object? FindCommand(Type type, object command, HashSet<object> visited)
    {
        if (!visited.Add(command))
        {
            return null;
        }

        if (type.IsInstanceOfType(command))
        {
            return command;
        }

        foreach (var property in command.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public |
                                                                 BindingFlags.NonPublic))
        {
            if (property.GetIndexParameters().Length == 0 &&
                property.GetCustomAttribute<SubcommandAttribute>() is not null &&
                property.GetValue(command) is { } child &&
                FindCommand(type, child, visited) is { } match)
            {
                return match;
            }
        }

        return null;
    }
}

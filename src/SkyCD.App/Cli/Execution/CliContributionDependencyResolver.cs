using System;
using System.Collections.Generic;
using System.Reflection;
using CommandDotNet;
using CommandDotNet.Builders;
using SkyCD.SDK.Console;

namespace SkyCD.Cli.Execution;

internal sealed class CliContributionDependencyResolver(object commandInstance) : IDependencyResolver
{
    public object Resolve(Type type)
    {
        if (TryResolve(type, out var existing))
        {
            return existing;
        }

        return ApplyJsonOutput(Activator.CreateInstance(type)!);
    }

    public bool TryResolve(Type type, out object instance)
    {
        var existing = FindCommand(type, commandInstance, new HashSet<object>(ReferenceEqualityComparer.Instance));
        if (existing is not null)
        {
            instance = ApplyJsonOutput(existing);
            return true;
        }

        instance = null!;
        return false;
    }

    private object ApplyJsonOutput(object instance)
    {
        if (commandInstance is IConsoleCommandJsonOutput root && instance is IConsoleCommandJsonOutput command)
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

using System;
using CommandDotNet.Builders;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Cli.Execution;

internal sealed class CliContributionDependencyResolver(object commandInstance) : IDependencyResolver
{
    public object Resolve(Type type)
    {
        if (type.IsInstanceOfType(commandInstance))
        {
            return commandInstance;
        }

        var instance = Activator.CreateInstance(type)!;
        if (commandInstance is ISupportsJsonOutput { JsonOutput: true } &&
            instance is ISupportsJsonOutput jsonCapable)
        {
            jsonCapable.JsonOutput = true;
        }

        return instance;
    }

    public bool TryResolve(Type type, out object instance)
    {
        if (type.IsInstanceOfType(commandInstance))
        {
            instance = commandInstance;
            return true;
        }

        instance = null!;
        return false;
    }
}

using System;
using CommandDotNet.Builders;
using SkyCD.Extensions.CommandDotNet;
using SkyCD.SDK.Console;

namespace SkyCD.Cli.Execution;

internal sealed class CliContributionDependencyResolver(object commandInstance) : IDependencyResolver
{
    private readonly CommandInstanceResolver resolver = new(commandInstance, instance =>
    {
        if (commandInstance is IConsoleCommandJsonOutput root && instance is IConsoleCommandJsonOutput command)
        {
            command.JsonOutput = root.JsonOutput;
        }
    });

    public object Resolve(Type type) => resolver.Resolve(type);

    public bool TryResolve(Type type, out object instance) => resolver.TryResolve(type, out instance);
}

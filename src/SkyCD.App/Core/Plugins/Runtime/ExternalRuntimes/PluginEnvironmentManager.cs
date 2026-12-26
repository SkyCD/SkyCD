using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Runtime.Environments.Management;
using SkyCD.Runtime.Environments.Models;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

internal sealed class PluginEnvironmentManager(ExternalRuntimeService service, string pluginId) : IRuntimeManager
{
    public Task<string?> ResolveRuntimePathAsync(Type providerType, Version? minimumVersion = null,
        CancellationToken cancellationToken = default) =>
        service.ResolveForPluginAsync(pluginId, providerType, minimumVersion, cancellationToken);

    public Task<string?> ResolveManagerPathAsync(Type providerType, string runtimePath, CancellationToken cancellationToken = default) =>
        service.ResolveManagerPathAsync(providerType, runtimePath, cancellationToken);

    public Task<IReadOnlyList<string>?> ResolveManagerArgsAsync(Type providerType, string runtimePath, CancellationToken cancellationToken = default) =>
        service.ResolveManagerArgsAsync(providerType, runtimePath, cancellationToken);

    public Task<RuntimeLaunch?> ResolveManagerLaunchAsync(Type providerType, string runtimePath, CancellationToken cancellationToken = default) =>
        service.ResolveManagerLaunchAsync(providerType, runtimePath, cancellationToken);

    public Task<RuntimeLaunch?> ResolveRuntimeLaunchAsync(Type providerType, string runtimePath, CancellationToken cancellationToken = default) =>
        service.ResolveRuntimeLaunchAsync(providerType, runtimePath, cancellationToken);

    public Task<int?> RunRuntimeAsync(Type providerType, string runtimePath, IReadOnlyList<string> arguments,
        string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null, CancellationToken cancellationToken = default) =>
        service.RunRuntimeAsync(providerType, runtimePath, arguments, workingDirectory, environment, cancellationToken);

    public Task<int?> RunManagerAsync(Type providerType, string runtimePath, IReadOnlyList<string> arguments,
        string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null, CancellationToken cancellationToken = default) =>
        service.RunManagerAsync(providerType, runtimePath, arguments, workingDirectory, environment, cancellationToken);
}

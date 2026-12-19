using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Runtime.Environments.Providers.NodeJs;
using SkyCD.Runtime.Environments.Providers.Python;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

/// <summary>Adapts the original SDK contract for installed plugins compiled against earlier SDK versions.</summary>
internal sealed class LegacyRuntimeManager(ExternalRuntimeService service, string pluginId) : IRuntimeManager
{
    internal static Type GetProviderType(RuntimeKind kind) => kind switch
    {
        RuntimeKind.NodeJs => typeof(NodeJsRuntimeProvider),
        RuntimeKind.Python => typeof(PythonRuntimeProvider),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public Task<string?> ResolveRuntimePathAsync(RuntimeKind kind, Version? minimumVersion = null,
        CancellationToken cancellationToken = default) =>
        service.ResolveForPluginAsync(pluginId, GetProviderType(kind), minimumVersion, cancellationToken);

    public Task<string?> ResolveManagerPathAsync(RuntimeKind kind, string runtimePath, CancellationToken cancellationToken = default) =>
        service.ResolveManagerPathAsync(GetProviderType(kind), runtimePath, cancellationToken);

    public Task<IReadOnlyList<string>?> ResolveManagerArgsAsync(RuntimeKind kind, string runtimePath, CancellationToken cancellationToken = default) =>
        service.ResolveManagerArgsAsync(GetProviderType(kind), runtimePath, cancellationToken);

    public async Task<RuntimeManagerLaunch?> ResolveManagerLaunchAsync(RuntimeKind kind, string runtimePath,
        CancellationToken cancellationToken = default)
    {
        var launch = await service.ResolveManagerLaunchAsync(GetProviderType(kind), runtimePath, cancellationToken);
        return launch is null ? null : new RuntimeManagerLaunch(launch.ExecutablePath, launch.PrefixArguments, launch.Environment);
    }

    public Task<int?> RunRuntimeAsync(RuntimeKind kind, string runtimePath, IReadOnlyList<string> arguments,
        string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null, CancellationToken cancellationToken = default) =>
        service.RunRuntimeAsync(GetProviderType(kind), runtimePath, arguments, workingDirectory, environment, cancellationToken);

    public Task<IRuntimeServiceHandle?> StartRuntimeServiceAsync(RuntimeKind kind, string runtimePath,
        IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null,
        CancellationToken cancellationToken = default) =>
        service.StartServiceForPluginAsync(pluginId, GetProviderType(kind), runtimePath, arguments, workingDirectory, environment, cancellationToken);

    public Task<int?> RunManagerAsync(RuntimeKind kind, string runtimePath, IReadOnlyList<string> arguments,
        string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null, CancellationToken cancellationToken = default) =>
        service.RunManagerAsync(GetProviderType(kind), runtimePath, arguments, workingDirectory, environment, cancellationToken);
}

using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.ExternalRuntimes;
using SkyCD.Runtime.Environments.Exceptions;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Runtime.PluginMarketplace.Installation.Exceptions;

namespace SkyCD.Plugin.Runtime.Installation;

/// <summary>Connects catalog plugin activation and removal to the host's external runtime service.</summary>
public sealed class PluginInstallLifecycle(ExternalRuntimeService? runtimes) : IPluginInstallLifecycle
{
    public async Task<PluginInstallResult> ActivateAsync(string pluginId, string contentRoot,
        string entryAssemblyPath, Func<PluginInstallResult> activate, CancellationToken cancellationToken)
    {
        if (runtimes is null)
        {
            return activate();
        }

        try
        {
            var entryAssembly = Path.Combine(contentRoot, entryAssemblyPath);
            var requirements = runtimes.ReadRequirements(entryAssembly);
            if (requirements.Count == 0)
            {
                return activate();
            }

            return await runtimes.ActivatePluginAsync(pluginId, requirements, activate,
                static result => result.IsSuccess, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is RuntimeUnavailableException or RuntimeVersionTooOldException or RuntimeProviderNotRegisteredException
                                              or IOException or InvalidDataException or BadImageFormatException or UnauthorizedAccessException
                                              or HttpRequestException or ArgumentException or JsonException
                                              or OperationCanceledException)
        {
            throw new PluginRuntimeProvisionException(pluginId, exception);
        }
    }

    public Task ReleaseAsync(string pluginId, CancellationToken cancellationToken) =>
        runtimes?.ReleasePluginAsync(pluginId) ?? Task.CompletedTask;

    public Task RetryCleanupAsync(CancellationToken cancellationToken) =>
        runtimes?.RetryCleanupAsync(cancellationToken) ?? Task.CompletedTask;
}

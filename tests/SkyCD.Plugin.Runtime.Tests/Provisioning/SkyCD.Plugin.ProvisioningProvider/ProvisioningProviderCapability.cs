using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Ownership;

namespace Tests.PluginProvisioningProvider;

public sealed class ProvisioningProviderCapability : IOwnershipProvider
{
    public Task SyncAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public override string ToString() => GetType().Assembly.GetName().Version?.ToString() ?? string.Empty;
}

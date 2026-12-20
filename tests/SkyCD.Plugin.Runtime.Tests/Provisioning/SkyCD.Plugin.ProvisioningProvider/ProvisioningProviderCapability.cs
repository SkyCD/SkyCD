using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Capabilities;

namespace Tests.PluginProvisioningProvider;

public interface IProviderOwnedCapability : IPluginCapability
{
}

public sealed class ProvisioningProviderCapability : IMenuPluginCapability, IProviderOwnedCapability
{
    public IReadOnlyCollection<MenuContribution> MenuContributions => [];

    public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    public override string ToString() => GetType().Assembly.GetName().Version?.ToString() ?? string.Empty;
}

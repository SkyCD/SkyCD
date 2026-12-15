using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Menu;

namespace Tests.PluginProvisioningProvider;

public sealed class ProvisioningProviderCapability : IMenuPluginCapability
{
    public IReadOnlyCollection<MenuContribution> GetMenuContributions() => [];

    public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    public override string ToString() => GetType().Assembly.GetName().Version?.ToString() ?? string.Empty;
}

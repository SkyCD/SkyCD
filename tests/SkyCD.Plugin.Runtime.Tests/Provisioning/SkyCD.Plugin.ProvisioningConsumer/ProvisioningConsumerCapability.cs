using SkyCD.SDK.Plugins;
using SkyCD.SDK.UI.Menu;
using Tests.PluginProvisioningProvider;

namespace Tests.PluginProvisioningConsumer;

public sealed class ProvisioningConsumerCapability(IPluginServiceContainer services) : IPluginCapability
{
    public IMenuPluginCapability? Injected => services.GetService<IMenuPluginCapability>();

    public object? ProviderOwned => services.GetService<IProviderOwnedCapability>();

    public object? NamedInstance => services.GetService("test-service");
}

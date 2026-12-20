using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Capabilities.Provisioning;
using Tests.PluginProvisioningProvider;

namespace Tests.PluginProvisioningConsumer;

public sealed class ProvisioningConsumerCapability(IPluginServiceContainer services) : IPluginCapability
{
    public IMenuPluginCapability? Injected => services.GetService<IMenuPluginCapability>();

    public object? ProviderOwned => services.GetService<IProviderOwnedCapability>();

    public object? NamedInstance => services.GetService("test-service");
}

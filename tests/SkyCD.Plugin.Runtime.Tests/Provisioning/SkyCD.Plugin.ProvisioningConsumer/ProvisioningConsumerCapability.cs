using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Capabilities.Provisioning;

namespace Tests.PluginProvisioningConsumer;

public sealed class ProvisioningConsumerCapability(IPluginServiceContainer services) : IPluginCapability
{
    public IMenuPluginCapability? Injected => services.GetService<IMenuPluginCapability>();

    public object? NamedInstance => services.GetService("test-service");
}

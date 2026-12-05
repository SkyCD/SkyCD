using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Ownership;
using SkyCD.SDK.Capabilities.Provisioning;

namespace Tests.PluginProvisioningConsumer;

public sealed class ProvisioningConsumerCapability : IPluginCapability,
    IRequiredPluginCapabilityConsumer<IOwnershipProvider>
{
    public IOwnershipProvider? Injected { get; private set; }

    public int Initializations { get; private set; }

    public void InitializeRequiredCapability(IOwnershipProvider? capability)
    {
        Injected = capability;
        Initializations++;
    }
}

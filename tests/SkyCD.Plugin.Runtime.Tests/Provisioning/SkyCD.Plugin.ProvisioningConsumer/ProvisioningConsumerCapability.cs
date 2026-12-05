using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Ownership;
using SkyCD.SDK.Capabilities.Provisioning;

namespace Tests.PluginProvisioningConsumer;

public sealed class ProvisioningConsumerCapability : IPluginCapability, IRequiredPluginCapabilityConsumer
{
    public IOwnershipProvider? Injected { get; private set; }

    public int Initializations { get; private set; }

    public string ProviderId => "tests.runtime.provisioning-provider";

    public void InitializeRequiredProvider(IPluginCapabilityProvider? provider)
    {
        Injected = provider?.GetCapability<IOwnershipProvider>();
        Initializations++;
    }
}

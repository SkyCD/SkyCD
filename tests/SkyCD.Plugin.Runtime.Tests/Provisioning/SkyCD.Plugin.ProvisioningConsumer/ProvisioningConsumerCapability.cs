using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Ownership;
using SkyCD.SDK.Capabilities.Provisioning;

namespace Tests.PluginProvisioningConsumer;

public sealed class ProvisioningConsumerCapability : IPluginCapability, IRequiredPluginConsumer
{
    public IOwnershipProvider? Injected { get; private set; }

    public object? NamedInstance { get; private set; }

    public int Initializations { get; private set; }

    public string ProviderId => "tests.runtime.provisioning-provider";

    public void InitializeRequiredPlugin(IPluginServiceContainer? provider)
    {
        Injected = provider?.GetService<IOwnershipProvider>();
        NamedInstance = provider?.GetService("test-service");
        Initializations++;
    }
}

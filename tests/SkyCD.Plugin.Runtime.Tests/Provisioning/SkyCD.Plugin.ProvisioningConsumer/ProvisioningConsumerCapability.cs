using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Capabilities.Provisioning;

namespace Tests.PluginProvisioningConsumer;

public sealed class ProvisioningConsumerCapability : IPluginCapability, IRequiredPluginConsumer
{
    public IMenuPluginCapability? Injected { get; private set; }

    public object? NamedInstance { get; private set; }

    public int Initializations { get; private set; }

    public string ProviderId => "tests.runtime.provisioning-provider";

    public void InitializeRequiredPlugin(IPluginServiceContainer? provider)
    {
        Injected = provider?.GetService<IMenuPluginCapability>();
        NamedInstance = provider?.GetService("test-service");
        Initializations++;
    }
}

using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Provisioning;

namespace Tests.PluginProvisioningConsumer;

public sealed class ProvisioningConsumerCapability : IPluginCapability, IRequiredPluginConsumer
{
    public ICatalogFileSource? Injected { get; private set; }

    public object? NamedInstance { get; private set; }

    public int Initializations { get; private set; }

    public string ProviderId => "tests.runtime.provisioning-provider";

    public void InitializeRequiredPlugin(IPluginServiceContainer? provider)
    {
        Injected = provider?.GetService<ICatalogFileSource>();
        NamedInstance = provider?.GetService("test-service");
        Initializations++;
    }
}

using SkyCD.SDK.Capabilities.Provisioning;

namespace SkyCD.Translation.Contracts;

/// <summary>Receives the translation provider after the host activates both plugins.</summary>
/// <remarks>
/// Implement this on a plugin capability and declare a required plugin dependency on
/// <see cref="ITranslator.ProviderId"/> in the consuming assembly. The host provisions the provider
/// through <see cref="IRequiredPluginCapabilityConsumer{TCapability}"/>.
/// </remarks>
public interface ITranslationConsumer : IRequiredPluginCapabilityConsumer<ITranslator>
{
    void InitializeTranslation(ITranslator translator);

    void IRequiredPluginCapabilityConsumer<ITranslator>.InitializeRequiredCapability(ITranslator? capability)
    {
        if (capability is not null)
        {
            InitializeTranslation(capability);
        }
    }
}
